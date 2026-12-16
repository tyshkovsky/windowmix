"""Silent Windows benchmark. No audio input, playback, setup or network."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import wave

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
WORKER = ROOT / "src/windowmix-stems.py"
ART = ROOT / "artifacts"
RATE = 44100
NAMES = ("vocals", "drums", "bass", "other")


def fixture():
    # Four two-second solo probes followed by 13 s of simultaneous sources.
    # The last section straddles the worker's 19-20 s crossfade.
    t = np.arange(21 * RATE) / RATE
    phase = 2 * np.pi * t
    beat = t % .5
    noise = np.random.default_rng(13).standard_normal(len(t))
    voice = sum(np.sin(h * (214 * phase + .8 * np.sin(5 * phase))) / h
                for h in range(1, 8)) * np.sin(np.pi * (t % 1)) ** 2
    drums = (np.sin(phase * 75 - 6 * np.exp(-100 * beat)) * np.exp(-19 * beat)
             + .24 * noise * np.exp(-70 * (t % .25)))
    bass = (np.sin(55 * phase) + .25 * np.sin(110 * phase)) * np.exp(-2 * beat)
    keys = sum(np.sin(f * phase) for f in (330, 415, 494)) * np.exp(-3 * (t % 1))
    refs = []
    for i, (signal, pan) in enumerate(zip((voice, drums, bass, keys), (.95, .7, 1, .45))):
        active = ((t >= 2*i) & (t < 2*i+2)) | (t >= 8)
        mono = signal * active * (6500 / np.max(np.abs(signal)))
        stereo = np.column_stack((mono, mono * pan))
        refs.append(np.rint(stereo[:, ::-1] if i == 3 else stereo))
    return np.array(refs)


def db(ratio):
    return round(20 * np.log10(max(abs(ratio), 1e-8)), 4)


def rms(x):
    return np.sqrt(np.mean(np.square(x)))


def scores(refs, tracks):
    full = slice(8 * RATE, None)
    result = {}
    for i, name in enumerate(NAMES):
        ref, out = refs[i, full], tracks[i, full]
        gain = np.sum(out * ref) / np.sum(ref * ref)
        leaks = {}
        for j, source in enumerate(NAMES):
            if j != i:
                solo = slice(2*j*RATE, (2*j+2)*RATE)
                leaks[source] = db(rms(tracks[i, solo]) / rms(refs[j, solo]))
        result[name] = dict(wanted_gain_db=db(gain), inverted=bool(gain < 0),
                            error_db=db(rms(out - ref) / rms(ref)), leakage_db=leaks)
    for label, region in (("sum_error_db", full), ("seam_error_db", slice(19*RATE, 20*RATE))):
        mix = refs[:, region].sum(axis=0)
        result[label] = db(rms(tracks[:, region].sum(axis=0) - mix) / rms(mix))
    return result


# Measure inside the Python process, since Windows venv launchers can spawn a child.
PROBE = """
import ctypes, runpy, sys
sys.argv = sys.argv[1:]
try:
    runpy.run_path(sys.argv[0], run_name="__main__")
finally:
    # PROCESS_MEMORY_COUNTERS starts with two DWORDs followed by eight SIZE_Ts.
    counters = (ctypes.c_size_t * (8 + 8 // ctypes.sizeof(ctypes.c_size_t)))()
    if not ctypes.windll.psapi.GetProcessMemoryInfo(ctypes.c_void_p(-1), counters, ctypes.sizeof(counters)):
        raise ctypes.WinError()
    print(counters[8 // ctypes.sizeof(ctypes.c_size_t)])
"""


def read_track(path, frames):
    with wave.open(str(path), "rb") as f:
        if f.getparams()[:5] != (2, 2, RATE, frames, "NONE"):
            raise ValueError(f"Bad WAV format or length: {path.name}")
        raw = f.readframes(frames)
        return np.frombuffer(raw, "<i2").reshape(frames, 2)


def run(mix, swapped, weights):
    with tempfile.TemporaryDirectory(dir=ART) as tmp:
        folder = Path(tmp)
        source, out = folder / "mix.wav", folder / "out"
        out.mkdir()
        pcm = (mix[:, ::-1] if swapped else mix).astype("<i2").tobytes()
        with wave.open(str(source), "wb") as w:
            w.setparams((2, 2, RATE, len(mix), "NONE", ""))
            w.writeframes(pcm)
        start = time.perf_counter()
        proc = subprocess.run([sys.executable, "-I", "-B", "-c", PROBE, str(WORKER),
                               "--input", str(source), "--output", str(out), "--weights", str(weights)],
                              cwd=folder, capture_output=True, text=True, timeout=600,
                              env=dict(os.environ, TEMP=tmp, TMP=tmp))
        elapsed = time.perf_counter() - start
        if proc.returncode:
            raise RuntimeError(proc.stdout + proc.stderr)
        paths = [out / (name + ".wav") for name in NAMES]
        if set(out.iterdir()) != set(paths):
            raise ValueError("Expected exactly four stem WAVs")
        tracks = np.stack([read_track(p, len(mix)) for p in paths]).astype(float)
        stats = dict(seconds=round(elapsed, 3), peak_working_set_bytes=int(proc.stdout.splitlines()[-1]),
                     input_sha256=hashlib.sha256(pcm).hexdigest(),
                     wav_sha256={p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in paths})
        return (tracks[:, :, ::-1] if swapped else tracks), stats


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="Run scorer controls without inference")
    args = parser.parse_args()
    refs = fixture()
    mix = refs.sum(axis=0)
    if np.max(np.abs(mix)) >= 32768:
        raise ValueError("Fixture overload")
    if args.check:
        ideal = scores(refs, refs)
        bad = scores(refs, refs[[1, 0, 2, 3]])
        if (ideal["sum_error_db"] != -160 or ideal["bass"]["wanted_gain_db"] != 0
                or bad["vocals"]["leakage_db"]["drums"] != 0
                or scores(refs, refs * .5)["other"]["wanted_gain_db"] != -6.0206
                or scores(refs, -refs)["vocals"]["inverted"] is not True):
            raise ValueError("Scorer controls failed")
        print("Perfect, swapped, attenuated and inverted controls passed")
        return
    ART.mkdir(exist_ok=True)
    home = os.getenv("WINDOWMIX_STEMS_HOME") or Path(os.environ["LOCALAPPDATA"]) / "WindowMix/StemTools"
    weights = Path(home).resolve() / "models/umxhq"
    report = dict(python=sys.version.split()[0], numpy=np.__version__, cpu=os.getenv("PROCESSOR_IDENTIFIER"),
                  worker_sha256=hashlib.sha256(WORKER.read_bytes()).hexdigest())
    for label in ("A", "B", "repeat_A"):
        tracks, stats = run(mix, label == "B", weights)
        report[label] = dict(**stats, scores=scores(refs, tracks))
        if label == "A":
            base = tracks
        else:
            report[label]["max_delta_from_A_lsb"] = np.max(np.abs(tracks - base), axis=(1, 2)).tolist()
    stable = report["A"]["wav_sha256"] == report["repeat_A"]["wav_sha256"]
    report["exact_repeat"] = stable
    print(json.dumps(report, indent=2))
    if not stable:
        raise SystemExit("Repeat WAVs differ")


if __name__ == "__main__":
    main()
