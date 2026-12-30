"""Local HERMES worker. The framed pipe accepts mono source WAVs only."""
import hashlib
import io
import os
import struct
import sys
from contextlib import ExitStack
from pathlib import Path

root = Path(os.environ["LOCALAPPDATA"]) / "Applio"
runtime = root / "data/runtime"
app = root / "app"
os.chdir(runtime)
os.environ.update(APPLIO_ROOT=str(runtime), APPLIO_CODE_ROOT=str(app), APPLIO_BACKEND_ROOT=str(app/"backend/applio"),
                  TORCH_FORCE_WEIGHTS_ONLY_LOAD="1", HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", OMP_NUM_THREADS="4")
os.environ.pop("TORCH_FORCE_NO_WEIGHTS_ONLY_LOAD",None)
sys.path[:0] = [str(app / "backend/applio"), str(app)]
folder = Path(__file__).resolve().parent
if len(sys.argv) != 3 or sys.argv[2] != "piper" or Path(sys.argv[1]).resolve() != folder:
    raise ValueError("Only the packaged local voice can be loaded")
model, index = folder / "HERMES.pth", folder / "HERMES.index"

INDEX_DIGEST = "PRIVATE_VOICE_NOT_DISTRIBUTED"

def validate():
    for path, sha in [(model,"PRIVATE_VOICE_NOT_DISTRIBUTED"), (index,INDEX_DIGEST)]:
        with path.open("rb") as f:
            if hashlib.file_digest(f,"sha256").hexdigest()!=sha:
                raise ValueError("Unexpected voice file")
    for name in ("predictors/rmvpe.pt","embedders/contentvec/pytorch_model.bin","embedders/contentvec/config.json"):
        if not (runtime/"rvc/models"/name).is_file():
            raise FileNotFoundError(name)

def _identity(stat):
    return stat.st_dev, stat.st_ino, stat.st_size, stat.st_mtime_ns, stat.st_ctime_ns


_CONTENTVEC_HASHES = (
    ("config.json", "2ddde063b795d38d9051a7215a092fecf4cfe148b54251e38de51d88d356898b"),
    ("pytorch_model.bin", "d8dd400e054ddf4e6be75dab5a2549db748cc99e756a097c496c099f65a4854e"),
)


def _pin_contentvec(files):
    # Stream each asset once while the inference packages are importing.
    # The digest and torch.load use the very same handle. No trust on disk.
    base = runtime / "rvc/models/embedders/contentvec"
    checked = []
    for name, digest in _CONTENTVEC_HASHES:
        path = base / name
        source = files.enter_context(path.open("rb"))
        stamp = _identity(os.fstat(source.fileno()))
        if hashlib.file_digest(source, "sha256").hexdigest() != digest:
            return None
        checked.append((path, source, stamp))
    return checked


def _verified_weights(checked):
    if checked is None:
        return None
    for path, source, stamp in checked:
        # On Windows fstat and stat may represent ctime differently.
        current = os.fstat(source.fileno())
        if _identity(current) != stamp or not os.path.samestat(path.stat(), current):
            raise ValueError("ContentVec changed during startup")
    weights = checked[-1][1]
    weights.seek(0)
    return weights


def load_contentvec(vc, pin):
    # Inference only, for the exact Applio ContentVec base checkpoint. Use
    # the same fp32 PyTorch operators without importing the Transformers
    # model registry or scanning every installed package on each launch.
    import torch
    import torch.nn.functional as F
    if (pin is None or vc.version != "v2" or not str(vc.config.device).startswith("cuda")
            or not hasattr(F, "scaled_dot_product_attention") or not hasattr(torch, "_weight_norm")):
        return vc.load_hubert("contentvec")
    source = _verified_weights(pin.result())
    if source is None:
        return vc.load_hubert("contentvec")
    # Restore one storage at a time to CUDA. Building the entire state dict
    # on the CPU first adds a second 360 MiB peak during the cold start.
    w = torch.load(source, map_location=vc.config.device, weights_only=True)
    pos = "encoder.pos_conv_embed.conv"
    kernel = torch._weight_norm(w[pos + ".weight_v"], w[pos + ".weight_g"], 2)

    def params(name):
        return w[name + ".weight"], w[name + ".bias"]

    def norm(x, name):
        return F.layer_norm(x, (x.size(-1),), *params(name))

    def encode(samples):
        # Applio supplies one unpadded waveform. No training masks or dropout.
        x = samples.unsqueeze(1)
        for i, stride in enumerate((5, 2, 2, 2, 2, 2, 2)):
            prefix = "feature_extractor.conv_layers.%d." % i
            x = F.conv1d(x, w[prefix + "conv.weight"], stride=stride)
            if i == 0:
                x = F.group_norm(x, 512, *params(prefix + "layer_norm"))
            x = F.gelu(x)
        x = norm(x.transpose(1, 2), "feature_projection.layer_norm")
        x = F.linear(x, *params("feature_projection.projection"))
        positions = F.conv1d(x.transpose(1, 2), kernel, w[pos + ".bias"], padding=64, groups=16)
        x = norm(x + F.gelu(positions[:, :, :-1]).transpose(1, 2), "encoder.layer_norm")
        for i in range(12):
            prefix = "encoder.layers.%d." % i
            heads = [F.linear(x, *params(prefix + "attention." + key + "_proj"))
                     .view(1, -1, 12, 64).transpose(1, 2) for key in ("q", "k", "v")]
            attended = F.scaled_dot_product_attention(*heads).transpose(1, 2).reshape_as(x)
            x = norm(x + F.linear(attended, *params(prefix + "attention.out_proj")), prefix + "layer_norm")
            hidden = F.gelu(F.linear(x, *params(prefix + "feed_forward.intermediate_dense")))
            x = norm(x + F.linear(hidden, *params(prefix + "feed_forward.output_dense")), prefix + "final_layer_norm")
        return {"last_hidden_state": x}

    vc.hubert_model = encode

class _SpeakerVectors:
    """Read the authenticated HERMES flat index directly from its file.

    Windows FAISS has no read-only IO_FLAG_MMAP hook. Only the pinned IVF
    layout is accepted. Leave the 209 MiB of embeddings in the OS file
    cache, where other processes can share them and Windows can evict them.
    """
    def __init__(self, source):
        import numpy as np
        import faiss
        import mmap
        import struct
        with source.open("rb") as handle:
            data = mmap.mmap(handle.fileno(), 0, access=mmap.ACCESS_READ)
        if hashlib.sha256(data).hexdigest() != INDEX_DIGEST:
            raise ValueError("Voice index changed before mapping")
        self.d, self.ntotal = struct.unpack_from("<IQ", data, 4)
        cells, probes = struct.unpack_from("<QQ", data, 37)
        start = 98
        head = start + cells * self.d * 4 + 9
        if ((self.d, self.ntotal, cells, probes) != (768, 71349, 1829, 1)
                or data[:4] != b"IwFl" or data[53:57] != b"IxF2"
                or data[head:head + 4] != b"ilar"
                or data[head + 20:head + 24] != b"full"):
            raise ValueError("Unexpected HERMES index format")
        self.quantizer = faiss.IndexFlatL2(self.d)
        self.quantizer.add(np.ndarray((cells, self.d), "<f4", data, start))
        sizes = np.ndarray((cells,), "<u8", data, head + 32)
        offset = head + 32 + cells * 8
        self.groups = []
        self.lookup = np.full(self.ntotal, -1, dtype=np.int64)
        for count in sizes.tolist():
            block = np.ndarray((count, self.d), "<f4", data, offset)
            size = self.d * 4
            ids = np.ndarray((count,), "<i8", data, offset + count * size)
            self.lookup[ids] = offset + np.arange(count) * size
            offset += count * (size + 8)
            self.groups.append((block, ids))
        if offset != len(data) or (self.lookup < 0).any():
            raise ValueError("Incomplete retrieval index")
        alignment = (head + 32 + cells * 8) % 4
        words = np.frombuffer(data, "<f4", offset=alignment)
        self.values = np.lib.stride_tricks.sliding_window_view(words, self.d)
        self.lookup = (self.lookup - alignment) // 4

    def __len__(self):
        return self.ntotal

    def __getitem__(self, ids):
        return self.values[self.lookup[ids]]

    def search(self, queries, k):
        import faiss
        import numpy as np
        _, groups = self.quantizer.search(queries, 1)
        scores = np.full((len(queries), k), np.finfo(np.float32).max, np.float32)
        keys = np.full(scores.shape, -1, dtype=np.int64)
        for row, group in enumerate(groups[:, 0]):
            if group < 0:
                continue
            vectors, ids = self.groups[group]
            distances = np.empty(len(ids), dtype=np.float32)
            faiss.fvec_L2sqr_ny(faiss.swig_ptr(distances), faiss.swig_ptr(queries[row]),
                                faiss.swig_ptr(vectors), self.d, len(ids))
            top = distances.argsort(kind="stable")[:k]
            scores[row, :len(top)] = distances[top]
            keys[row, :len(top)] = ids[top]
        return scores, keys


class _PinnedIndex:
    def __init__(self, cache):
        self.stamp = _identity(index.stat())
        self.index = self.vectors = _SpeakerVectors(index)
        if self.stamp != _identity(index.stat()):
            raise ValueError("Voice index changed during startup")

    def get(self, filename, rate):
        if (filename != str(index) or rate != .5 or self.stamp != _identity(index.stat())):
            raise ValueError("Unexpected index or retrieval settings")
        return self.index, self.vectors


def load():
    from concurrent.futures import ThreadPoolExecutor

    def can_prime(device):
        return (getattr(torch.version, "hip", None) is None and torch.cuda.is_available()
                and "NVIDIA" in torch.cuda.get_device_name(device).upper())

    def warm_cuda():
        # Exercise the same CUDA libraries as RMVPE and ContentVec whilst the
        # host loads weights. No voice data, random state changes or playback.
        if not can_prime(0):
            return
        with torch.no_grad():
            x = torch.zeros((128, 128), device="cuda:0")
            torch.matmul(x, x)
            torch.stft(x[0], n_fft=32, hop_length=8, window=x[0, :32], return_complex=True)
            torch.nn.functional.conv2d(x.view(1, 1, 128, 128), x[:16, :9].reshape(16, 1, 3, 3), padding=1)
            torch.nn.functional.conv1d(x.view(1, 128, 128), x.view(128, 128, 1))

    def preload_signal():
        from scipy import signal
        return signal

    def preload_rms():
        from librosa.feature import rms
        return rms

    def prepare_decoder():
        # Launch the first inference kernels while ContentVec loads. Use
        # synthetic features only. The decoder adds random excitation, so
        # preserve the generator state for the first real response.
        device = vc.config.device
        try:
            with torch.no_grad(), torch.random.fork_rng(devices=[device]):
                n = 384
                features = torch.zeros((1, n, vc.text_enc_hidden_dim), device=device)
                lengths = torch.tensor([n], device=device)
                pitch = torch.ones((1, n), device=device, dtype=torch.long)
                speaker = torch.zeros_like(lengths)
                vc.net_g.infer(features, lengths, pitch, pitch.float(), speaker)
        except (RuntimeError, ValueError, TypeError):
            # A device can reject priming whilst the other models load.
            # Real inference below still checks the output and reports errors.
            pass

    def prepare_pitch():
        from rvc.lib.predictors.f0 import RMVPE
        predictor = RMVPE(device=vc.config.device, sample_rate=16000, hop_size=160)
        # Use the idle pitch model while the decoder and index are loading.
        # No microphone data, generated speech, or mutable user settings.
        if can_prime(vc.config.device):
            try:
                predictor.get_f0(numpy.zeros(8000, dtype="float32"))
            except (RuntimeError, ValueError):
                # Some predictor versions reject short silence. The first
                # real waveform still goes through ordinary pitch extraction.
                pass
        return predictor

    with ExitStack() as files, ThreadPoolExecutor(max_workers=3) as loader:
        verified = loader.submit(validate)
        import numpy
        signal_ready = loader.submit(preload_signal)
        import torch
        device_ready = loader.submit(warm_cuda)
        signal_ready.result()
        rms_ready = loader.submit(preload_rms)

        def check_embedding():
            verified.result()
            return _pin_contentvec(files)

        pin = loader.submit(check_embedding) if torch.cuda.is_available() else None
        from backend.python.inference.optimized import install
        install()
        from rvc.infer.infer import VoiceConverter
        verified.result()
        vc = VoiceConverter()
        fast = pin is not None and str(vc.config.device).startswith("cuda")
        pitch = loader.submit(prepare_pitch) if fast else None
        vc.get_vc(str(model),0,"torch")
        if vc.tgt_sr!=40000 or not vc.use_f0:
            raise ValueError("Unsupported checkpoint")
        # This resident worker calls the loaded PyTorch decoder directly.
        # Applio also keeps its original CPU checkpoint for model switching,
        # which always uses a fresh worker here. Release only that duplicate.
        if fast and isinstance(getattr(vc, "cpt", None), dict):
            vc.cpt = None
        pending_index = loader.submit(_PinnedIndex, vc.vc.index_cache)
        if fast and can_prime(vc.config.device):
            content = loader.submit(load_contentvec, vc, pin)
            prepare_decoder()
            content.result()
        else:
            load_contentvec(vc, pin)
        vc.vc.index_cache = pending_index.result()
        idx, vectors = vc.vc.index_cache.get(str(index), .50)
        rms_ready.result()
        if pitch is not None and vc.vc.sample_rate == 16000 and vc.vc.window == 160:
            vc.vc.f0_models["rmvpe"] = pitch.result()
        try:
            device_ready.result()
        except RuntimeError:
            # A device may support conversion without this optional warm-up.
            # Model loading and real conversion failures still propagate.
            pass
    if idx is None or idx.d!=vc.text_enc_hidden_dim or idx.ntotal < 8 or vc.vc.index_cache.index is None:
        raise ValueError("Retrieval unavailable")
    return vc

def render(vc,audio):
    import torch, numpy as np, soundfile as sf, soxr
    samples,sr=sf.read(io.BytesIO(audio),dtype="float32")
    if samples.ndim!=1 or not 0.08*sr<len(samples)<100*sr:
        raise ValueError("Invalid input")
    samples=soxr.resample(samples,sr,16000)
    samples/=max(1.0,np.max(np.abs(samples))/.95)
    with torch.no_grad():
        converted=vc.vc.pipeline(model=vc.hubert_model, net_g=vc.net_g, sid=0, audio=samples, pitch=0, f0_method="rmvpe",
            file_index=str(index),index_rate=.50,pitch_guidance=vc.use_f0,volume_envelope=.25,version=vc.version,
            protect=.33,f0_autotune=False,f0_autotune_strength=1.,proposed_pitch=False,proposed_pitch_threshold=155.)
    if vc.vc.index_cache.index is None or not np.isfinite(converted).all() or np.max(np.abs(converted))<.005:
        raise ValueError("Invalid conversion")
    buf=io.BytesIO()
    sf.write(buf,converted,40000,format="WAV",subtype="PCM_16")
    return buf.getvalue()

def read_frame(stream):
    header = stream.read(4)
    if len(header) != 4:
        return None
    size, = struct.unpack("<i", header)
    if size == 0:
        return b""
    if not 44 <= size <= 8000000:
        raise ValueError("Invalid speech frame")
    data = stream.read(size)
    if len(data) != size:
        raise EOFError()
    if data[:4] != b"RIFF" or data[8:12] != b"WAVE":
        raise ValueError("Expected local source audio")
    return data


def main():
    # Native runtime and library chatter must never enter the framed audio pipe.
    output = os.fdopen(os.dup(sys.stdout.fileno()), "wb")
    os.dup2(sys.stderr.fileno(), sys.stdout.fileno())
    stream = sys.stdin.buffer
    try:
        vc = load()
    except Exception:
        output.write(b"FAIL")
        output.flush()
        return 1
    output.write(b"CUDA" if str(vc.config.device).startswith("cuda") else b"CPU ")
    output.flush()
    while True:
        try:
            data = read_frame(stream)
        except (ValueError, EOFError):
            return 3
        if data is None:
            return 0
        if not data:
            output.write(struct.pack("<i", 0))
            output.flush()
            continue
        try:
            result = render(vc, data)
            output.write(struct.pack("<I", len(result)))
            output.write(result)
            output.flush()
            del result
        except Exception:
            output.write(struct.pack("<I", 0))
            output.flush()
            return 2
        finally:
            del data


if __name__ == "__main__":
    sys.exit(main())
