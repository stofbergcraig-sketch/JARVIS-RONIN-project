#include <cstdint>
#include "api/audio/builtin_audio_processing_builder.h"
#include "api/environment/environment_factory.h"

struct EchoProcessor {
    webrtc::scoped_refptr<webrtc::AudioProcessing> apm;
    webrtc::StreamConfig mono{16000, 1};
    int16_t render_output[160];
};

extern "C" __declspec(dllexport) EchoProcessor* hermes_echo_create() noexcept {
    try {
        webrtc::AudioProcessing::Config config;
        config.echo_canceller.enabled = true;
        config.high_pass_filter.enabled = true;
        config.noise_suppression.enabled = true;
        auto apm = webrtc::BuiltinAudioProcessingBuilder(config).Build(webrtc::CreateEnvironment());
        if (apm) return new EchoProcessor{apm};
    } catch (...) {}
    return nullptr;
}

extern "C" __declspec(dllexport) int hermes_echo_process(EchoProcessor* state,
    const int16_t* render, const int16_t* microphone, int16_t* clean) noexcept {
    if (!state) return -1;
    int result = state->apm->ProcessReverseStream(render, state->mono, state->mono, state->render_output);
    if (result != 0) return result;
    state->apm->set_stream_delay_ms(50);
    return state->apm->ProcessStream(microphone, state->mono, state->mono, clean);
}

extern "C" __declspec(dllexport) void hermes_echo_destroy(EchoProcessor* state) noexcept {
    delete state;
}
