"""Unit replies and announcer lines, spoken by two free speech programs from Ubuntu's package archive (pico2wave and
flite) and run through a radio filter. apt-get install libttspico-utils flite ffmpeg"""
import os
import subprocess
import tempfile

import numpy as np
from scipy.io import wavfile
from scipy.signal import resample_poly

from dsp import SR, bp, fade, hp, lp, noise, norm, rng, sat, t_

# speaker, pitch (also changes the size of the voice), speed
CAST = {
    "alliance_infantry": ("rms", 1.04, 1.18), "alliance_vehicle": ("rms", 0.93, 1.12), "alliance_pilot": ("en-US", 0.95, 1.12),
    "alliance_naval": ("en-GB", 0.86, 1.02), "alliance_eva": ("en-GB", 1.0, 1.0),
    "dominion_infantry": ("awb", 0.9, 1.1), "dominion_vehicle": ("rms", 0.83, 1.08), "dominion_pilot": ("awb", 1.0, 1.15),
    "dominion_naval": ("awb", 0.8, 1.0), "dominion_eva": ("en-US", 0.84, 0.98),
}

LINES = {
    "alliance_infantry": {"select": ("Ready, Commander.", "Squad here.", "Standing by.", "What's the word?"),
                          "move": ("Moving out.", "On our way.", "Copy that.", "Double time!"),
                          "attack": ("Engaging!", "Open fire!", "Target in sight.", "Take them down!")},
    "alliance_vehicle": {"select": ("Armor ready.", "Engine running.", "Crew standing by.", "Awaiting orders."),
                         "move": ("Rolling out.", "Moving to position.", "Roger, on the move.", "Understood."),
                         "attack": ("Gunner, fire!", "Target locked.", "Bringing the gun around.", "Engaging armor.")},
    "alliance_pilot": {"select": ("Flight ready.", "Go for orders.", "On station.", "Reading you clear."),
                       "move": ("New heading.", "Changing course.", "Roger that.", "Inbound."),
                       "attack": ("Beginning attack run.", "Weapons hot.", "Tally target.", "Cleared hot.")},
    "alliance_naval": {"select": ("Bridge here.", "Helm ready.", "All hands ready.", "Captain on deck."),
                       "move": ("Setting course.", "All ahead full.", "Aye, Commander.", "Coming about."),
                       "attack": ("Battle stations!", "Main guns, fire!", "Firing solution ready.", "Engage the enemy!")},
    "dominion_infantry": {"select": ("For the Dominion.", "Comrades ready.", "Your orders?", "We serve."),
                          "move": ("Forward!", "As you command.", "We march.", "Marching."),
                          "attack": ("No mercy!", "Crush them!", "For the foundries!", "Attack!")},
    "dominion_vehicle": {"select": ("Iron is ready.", "Tank crew ready.", "Command us.", "Steel stands ready."),
                         "move": ("Tracks turning.", "Advancing.", "It will be done.", "Onward."),
                         "attack": ("Break their line!", "Load the shell!", "Grind them down!", "Fire the main gun!")},
    "dominion_pilot": {"select": ("Wings ready.", "Pilot reporting.", "Give me a target.", "In the air."),
                       "move": ("Flying there now.", "Course set.", "Yes, Commander.", "On the wind."),
                       "attack": ("Death from above!", "Diving in!", "They will burn.", "Attacking now.")},
    "dominion_naval": {"select": ("Fleet ready.", "The sea is ours.", "Captain listening.", "Guns manned."),
                       "move": ("Full steam ahead.", "Cutting the waves.", "At once.", "New course."),
                       "attack": ("Sink them!", "All guns, fire!", "Send them to the bottom!", "Broadside!")},
}

EVA = {
    "construction_complete": "Construction complete.", "unit_ready": "Unit ready.", "research_complete": "Research complete.",
    "insufficient_funds": "Insufficient funds.", "silos_needed": "Storage full. Silos needed.", "low_power": "Low power.",
    "power_restored": "Power restored.", "base_attack": "Our base is under attack.", "harvester_attack": "Harvester under attack.",
    "building_lost": "Structure destroyed.", "unit_lost": "Unit lost.", "power_ready": "Support power ready.",
    "super_launch": "Warning. Enemy superweapon launched.", "super_detected": "Warning. Enemy superweapon detected.",
    "captured": "Structure captured.", "lost_capture": "The enemy has captured our structure.", "reinforcements": "Reinforcements have arrived.",
    "cannot_build": "Cannot build there.", "victory": "Mission accomplished.", "defeat": "Mission failed.", "new_objective": "New objective received.",
    "battle_control": "Battle control online.",
}


def speak(speaker, text):
    with tempfile.TemporaryDirectory() as d:
        p = os.path.join(d, "a.wav")
        if speaker.startswith("en-"):
            subprocess.run(["pico2wave", "-l", speaker, "-w", p, text], check=True)
        else:
            subprocess.run(["flite", "-voice", speaker, "-t", text, "-o", p], check=True, stdout=subprocess.DEVNULL)
        sr, x = wavfile.read(p)
    return resample_poly(x.astype(float) / 32768, SR, sr)


def shift(x, pitch, speed):
    """Pitch and speed change with ffmpeg: resampling moves the pitch, atempo restores the length."""
    p = subprocess.run(["ffmpeg", "-v", "error", "-f", "f64le", "-ar", str(SR), "-ac", "1", "-i", "-", "-af",
                        f"asetrate={int(SR * pitch)},aresample={SR},atempo={speed / pitch:.4f}", "-f", "f64le", "-"],
                       input=x.astype("<f8").tobytes(), capture_output=True, check=True)
    return np.frombuffer(p.stdout, "<f8").copy()


def trim_silence(x):
    a = np.convolve(np.abs(x), np.ones(400) / 400, "same")
    i = np.nonzero(a > 0.02 * a.max())[0]
    return x[max(0, i[0] - 600): i[-1] + 1600]


def level(x):
    """Even loudness: a slow compressor followed by soft clipping."""
    env = np.sqrt(lp(x * x, 9, 1).clip(1e-7))
    return sat(norm(x / (env + 0.12 * env.max()) ** 0.75, 1.0), 1.6)


def radio(x, r, eva=False):
    if eva:                                         # clean studio voice with a slight metallic doubling
        x = level(hp(x, 140))
        d = np.zeros(len(x) + 900)
        d[: len(x)] += x
        d[420:420 + len(x)] += x * 0.28
        d[870:870 + len(x)] += x * 0.16
        return norm(fade(d, 0.002, 0.02), 0.8)
    x = sat(bp(level(x), 380, 3300), 2.4)
    pre, post = int(0.05 * SR), int(0.07 * SR)
    y = np.concatenate([np.zeros(pre), x, np.zeros(post)])
    hiss = bp(noise(r, len(y) / SR + 0.01), 700, 3600)[: len(y)]
    y = y + hiss * 0.07
    y[:pre] += hiss[:pre] * 0.55                    # key-down and key-up squelch
    y[-post:] += hiss[-post:] * np.linspace(0.8, 0.1, post)
    return norm(fade(y, 0.003, 0.01), 0.75)


def jobs():
    """(file name, cast key, text)"""
    for who, kinds in LINES.items():
        for kind, texts in kinds.items():
            for i, s in enumerate(texts):
                yield f"{who}_{kind}_{i}", who, s
    for side in ("alliance", "dominion"):
        for key, s in EVA.items():
            yield f"{side}_eva_{key}", f"{side}_eva", s


def render(name, who, text):
    speaker, pitch, speed = CAST[who]
    x = trim_silence(speak(speaker, text))
    x = shift(x, pitch, speed)
    return radio(x, rng(name), who.endswith("eva"))
