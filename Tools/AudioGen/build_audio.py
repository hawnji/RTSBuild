"""Renders all game audio to Assets/_Project/Resources/Audio as Ogg Vorbis.

    pip install numpy scipy;  apt-get install ffmpeg libttspico-utils flite
    python3 build_audio.py [sfx] [voice] [music] [--only NAME] [--out DIR]
"""
import argparse
import os
from concurrent.futures import ProcessPoolExecutor

os.environ.setdefault("OMP_NUM_THREADS", "1")

import dsp  # noqa: E402
import music  # noqa: E402
import sfx  # noqa: E402
import voices  # noqa: E402

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Assets", "_Project", "Resources", "Audio")


def work(job):
    kind, name, args, path = job
    x = {"sfx": sfx.render, "voice": voices.render, "music": music.render}[kind](*args)
    dsp.save(path, x, {"sfx": 4, "voice": 3, "music": 4}[kind])
    return f"{kind:6}{name:34}{len(x) / dsp.SR:6.2f}s {os.path.getsize(path) // 1024:5} KB"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("kinds", nargs="*")
    ap.add_argument("--only")
    ap.add_argument("--out", default=OUT)
    a = ap.parse_args()
    kinds = a.kinds or ["sfx", "voice", "music"]
    jobs = []
    if "music" in kinds:
        jobs += [("music", n, (n,), f"{a.out}/Music/{n}.ogg") for n in music.THEMES]
    if "sfx" in kinds:
        jobs += [("sfx", k, (k, v), f"{a.out}/Sfx/{k}_{v}.ogg") for k, (n, _) in sfx.SFX.items() for v in range(n)
                 if k not in ("ack", "radio_long")]
    if "voice" in kinds:
        jobs += [("voice", n, (n, w, t), f"{a.out}/Voice/{n}.ogg") for n, w, t in voices.jobs()]
    if a.only:
        jobs = [j for j in jobs if j[1].startswith(a.only)]
    with ProcessPoolExecutor(os.cpu_count()) as ex:
        for line in ex.map(work, jobs):
            print(line, flush=True)


if __name__ == "__main__":
    main()
