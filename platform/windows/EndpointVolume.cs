using System;
using System.Runtime.InteropServices;
using System.Threading;
using Hermes.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Hermes.Platform
{
    // Serialise the read/modify/write across the command worker and the UI queue.
    // Resolve the default multimedia device on every request. Never replay a write
    // against a replacement device when a headset disconnects during an operation.
    internal static class EndpointVolume
    {
        private static readonly object Gate = new object();

        // NAudio 1.10 enumerates the property store twice for FriendlyName.
        // Cache only this label, keyed by endpoint ID. Level and mute always
        // come directly from Windows, even while the label is being resolved.
        private static volatile Tuple<string, string> label;

        internal static OutputState Apply(int? level, bool relative, bool? mute, CancellationToken token)
        {
            if (level < (relative ? -100 : 0) || level > 100 || (relative && !level.HasValue) ||
                (level.HasValue && mute.HasValue))
                throw new ArgumentOutOfRangeException("level");
            VoicePolicy.RequireLiveAudio();
            lock (Gate)
            {
                token.ThrowIfCancellationRequested();
                using (var devices = new MMDeviceEnumerator())
                using (var endpoint = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    var volume = endpoint.AudioEndpointVolume;
                    var known = label;
                    string name = known != null && known.Item1 == endpoint.ID ? known.Item2 : "Default Windows output";
                    int target = level.GetValueOrDefault();
                    if (relative) target = Math.Max(0, Math.Min(100, Percent(volume.MasterVolumeLevelScalar) + target));
                    token.ThrowIfCancellationRequested();
                    if (level.HasValue) volume.MasterVolumeLevelScalar = target / 100f;
                    if (mute.HasValue) volume.Mute = mute.Value; // Preserve the hardware level.
                    var state = new OutputState(Percent(volume.MasterVolumeLevelScalar), volume.Mute, name);
                    if (level.HasValue || mute.HasValue)
                    {
                        using (var current = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                            if (endpoint.ID != current.ID)
                                throw new InvalidOperationException("The default output changed during the request.");
                        if ((mute.HasValue && state.Muted != mute.Value) ||
                            (level.HasValue && Math.Abs(target - state.Level) > 1))
                            throw new InvalidOperationException("Windows did not confirm the requested volume.");
                    }
                    return state;
                }
            }
        }

        private static int Percent(float value)
        {
            if (float.IsNaN(value) || value < 0f || value > 1f)
                throw new InvalidOperationException("The audio endpoint returned an invalid level.");
            return (int)Math.Round(value * 100, MidpointRounding.AwayFromZero);
        }

        internal static IDisposable Watch(Action changed) { VoicePolicy.RequireLiveAudio(); return new Observer(changed); }

        // Device and volume callbacks must not block or unregister themselves.
        // Defer rebinding to the pool and coalesce bursts during a device switch.
        private sealed class Observer : IMMNotificationClient, IDisposable
        {
            private readonly object gate = new object();
            private readonly MMDeviceEnumerator devices = new MMDeviceEnumerator();
            private readonly Action changed;
            private MMDevice endpoint;
            private volatile bool disposed;
            private int pending, rebindPending;
            private string activeId;

            internal Observer(Action changed)
            {
                this.changed = changed;
                try
                {
                    Marshal.ThrowExceptionForHR(devices.RegisterEndpointNotificationCallback(this));
                    Bind();
                }
                catch { Dispose(); throw; }
            }

            private void Bind()
            {
                lock (gate)
                {
                    if (disposed) return;
                    try
                    {
                        Release();
                        endpoint = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                        endpoint.AudioEndpointVolume.OnVolumeNotification += Notify;
                        activeId = endpoint.ID;
                        ThreadPool.QueueUserWorkItem(ResolveLabel, activeId);
                    }
                    // The default endpoint can be absent while Bluetooth reconnects.
                    catch (COMException) { }
                    catch (InvalidOperationException) { }
                }
            }

            private void ResolveLabel(object id)
            {
                if (disposed) return;
                try
                {
                    string name;
                    using (var source = new MMDeviceEnumerator())
                    using (var device = source.GetDevice((string)id))
                        name = device.FriendlyName;
                    lock (gate)
                    {
                        if (disposed || activeId != (string)id || string.IsNullOrWhiteSpace(name)) return;
                        label = Tuple.Create(activeId, name);
                    }
                    Schedule(false);
                }
                catch (COMException) { }
                catch (InvalidOperationException) { }
                catch (UnauthorizedAccessException) { }
            }

            private void Notify(AudioVolumeNotificationData data) { Schedule(false); }
            private void Schedule(bool rebind)
            {
                if (disposed) return;
                if (rebind) Interlocked.Exchange(ref rebindPending, 1);
                if (Interlocked.Exchange(ref pending, 1) != 0) return;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Interlocked.Exchange(ref pending, 0);
                    if (Interlocked.Exchange(ref rebindPending, 0) != 0) Bind();
                    if (!disposed) changed();
                });
            }

            public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id)
            {
                if (flow == DataFlow.Render && role == Role.Multimedia) Schedule(true);
            }
            public void OnDeviceStateChanged(string id, DeviceState state) { Schedule(true); }
            public void OnDeviceAdded(string id) { }
            public void OnDeviceRemoved(string id) { }
            public void OnPropertyValueChanged(string id, PropertyKey key)
            {
                if (id == activeId && key.Equals(PropertyKeys.PKEY_Device_FriendlyName)) Schedule(true);
            }

            private void Release()
            {
                var old = endpoint;
                endpoint = null;
                activeId = null;
                if (old == null) return;
                try { old.AudioEndpointVolume.OnVolumeNotification -= Notify; }
                catch (COMException) { }
                finally { old.Dispose(); }
            }

            public void Dispose()
            {
                lock (gate)
                {
                    if (disposed) return;
                    disposed = true;
                    try { devices.UnregisterEndpointNotificationCallback(this); }
                    catch (COMException) { }
                    try { Release(); }
                    catch (COMException) { }
                    devices.Dispose();
                }
            }
        }
    }
}
