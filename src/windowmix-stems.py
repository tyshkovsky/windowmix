"""WindowMix's offline Open-Unmix worker."""

import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import wave


RATE = 44_100
CHANNELS = 2
WINDOW = 20 * RATE
OVERLAP = RATE
CHECKPOINT_BYTES = 35_637_796
WEIGHTS = {
    "vocals": ("vocals-b62c91ce.pth", "b62c91cedbc7a066f1778ead5b5cecb377aa3a46a31af1cce7c5c8769339d083"),
    "drums": ("drums-9619578f.pth", "9619578f885c54737cb0234f9f9a4a679ee4f31438fd77fd1dbe02bb16c2da0a"),
    "bass": ("bass-8d85a5bd.pth", "8d85a5bd3f996a8867fca0e8442e077e5a3f5ec747a6112742452a8f347b39c8"),
    "other": ("other-b52fbbf7.pth", "b52fbbf76479e752bd72e02304c602ac7802aa5bfbfb9cd12054b2695d5093ab"),
}


class WorkerError(Exception):
    """A message that can be displayed to the WindowMix user."""


def report(**message):
    print(json.dumps(message), flush=True)


def verified_weights(folder, stem):
    name, expected = WEIGHTS[stem]
    try:
        with (folder / name).open("rb") as source:
            data = source.read(CHECKPOINT_BYTES + 1)
    except OSError as error:
        raise WorkerError("UMX-HQ model files are missing. Run Stem Engine setup again.") from error
    if len(data) != CHECKPOINT_BYTES or hashlib.sha256(data).hexdigest() != expected:
        raise WorkerError("A UMX-HQ model file failed verification. Run Stem Engine setup again.")
    # Deserialize these exact verified bytes even if a file is replaced concurrently.
    return io.BytesIO(data)


def separate(args):
    from contextlib import ExitStack

    report(progress=0)
    if not args.output.is_dir() or any(args.output.iterdir()):
        raise WorkerError("The stem output directory must already exist and be empty.")
    if not args.input.is_file():
        raise WorkerError("The input WAV could not be opened.")
    try:
        import numpy as np
        import openunmix
        import torch
    except (ImportError, OSError) as error:
        raise WorkerError("The Stem Engine packages could not be loaded. Run Stem Engine setup again.") from error
    if torch.__version__ != "2.11.0+cpu":
        raise WorkerError("The Stem Engine needs the pinned Windows CPU runtime. Run setup again.")

    torch.set_num_threads(min(4, os.cpu_count() or 1))
    torch.set_num_interop_threads(1)
    # Build the official architecture locally, then load only verified tensor data.
    # Do not let the library fetch a checkpoint.
    model = openunmix.umxhq(targets=list(WEIGHTS), device="cpu", pretrained=False)
    for index, stem in enumerate(WEIGHTS, start=1):
        state = torch.load(verified_weights(args.weights, stem), map_location="cpu", weights_only=True)
        # These original checkpoints also saved the analysis window and rate.
        # UMX 1.3.0 now stores those in the separator above the target network.
        for key in ("sample_rate", "stft.window", "transform.0.window"):
            state.pop(key, None)
        model.target_models[stem].load_state_dict(state)
        report(progress=.05 * index)
    model.freeze()

    with ExitStack() as opened:
        try:
            source = opened.enter_context(wave.open(str(args.input), "rb"))
        except (wave.Error, EOFError, OSError) as error:
            raise WorkerError("The input must be a readable PCM WAV.") from error
        total_frames = source.getnframes()
        if (source.getframerate(), source.getnchannels(), source.getsampwidth(), source.getcomptype()) != (
            RATE, CHANNELS, 2, "NONE"
        ) or total_frames <= 0:
            raise WorkerError("The input must be a nonempty 44.1 kHz stereo 16-bit PCM WAV.")

        outputs = {}
        for stem in WEIGHTS:
            target = args.output / f"{stem}.wav"
            stream = opened.enter_context(target.open("xb"))
            writer = opened.enter_context(wave.open(stream, "wb"))
            writer.setparams((CHANNELS, 2, RATE, total_frames, "NONE", "not compressed"))
            outputs[stem] = writer

        # Crossfade predictions in the shared second of adjacent windows. The
        # separate files retain identical frame counts and sample alignment.
        blend = np.linspace(0, 1, OVERLAP, dtype=np.float32).reshape(1, OVERLAP, 1)
        carry = None
        start = 0
        written = 0
        with torch.inference_mode():
            while start < total_frames:
                frames = min(WINDOW, total_frames - start)
                source.setpos(start)
                pcm = source.readframes(frames)
                if len(pcm) != frames * CHANNELS * 2:
                    raise WorkerError("The input WAV ended before its declared length.")
                values = np.frombuffer(pcm, dtype="<i2").reshape(frames, CHANNELS)
                signal = torch.from_numpy(values.T.astype(np.float32) / 32768).unsqueeze(0)
                if frames < 4096:
                    signal = torch.nn.functional.pad(signal, (0, 4096 - frames))
                estimates = model(signal)[0, :, :, :frames]
                if not bool(torch.isfinite(estimates).all()):
                    raise WorkerError("The Stem Engine produced invalid audio.")
                separated = estimates.permute(0, 2, 1).contiguous().numpy()
                if carry is not None:
                    separated[:, :OVERLAP] = carry * (1 - blend) + separated[:, :OVERLAP] * blend
                last = start + frames == total_frames
                count = frames if last else frames - OVERLAP
                for track, writer in zip(separated, outputs.values()):
                    output_pcm = np.rint(track[:count] * 32768).clip(-32768, 32767).astype("<i2")
                    writer.writeframesraw(output_pcm.tobytes())
                written += count
                if last:
                    break
                report(progress=.2 + .79 * written / total_frames)
                carry = separated[:, count:].copy()
                start += count
        if written != total_frames:
            raise WorkerError("The Stem Engine did not finish writing all four tracks.")
    report(progress=1)


def main():
    parser = argparse.ArgumentParser(description="WindowMix local four-stem worker")
    parser.add_argument("--weights", type=Path, required=True)
    parser.add_argument("--input", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    try:
        separate(args)
    except WorkerError as error:
        report(error=str(error))
        return 1
    except Exception:
        report(error="The Stem Engine could not separate this audio. Check the setup and try again.")
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
