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
    "militia_infantry": ("kal", 1.02, 1.15), "militia_vehicle": ("rms", 1.0, 1.16), "militia_pilot": ("slt", 0.94, 1.14),
    "militia_naval": ("kal", 0.86, 1.05), "militia_eva": ("slt", 0.92, 1.04),
    "mirror_infantry": ("slt", 1.06, 1.1), "mirror_vehicle": ("en-GB", 1.1, 1.06), "mirror_pilot": ("en-US", 1.1, 1.1),
    "mirror_naval": ("slt", 0.9, 1.0), "mirror_eva": ("en-GB", 1.14, 1.0),
    "warlords_infantry": ("awb", 0.8, 1.06), "warlords_vehicle": ("rms", 0.74, 1.02), "warlords_pilot": ("en-GB", 0.8, 1.06),
    "warlords_naval": ("awb", 0.72, 0.98), "warlords_eva": ("rms", 0.72, 0.94),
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
    "militia_infantry": {"select": ("Who's asking?", "We know these hills.", "Quiet now.", "Locals ready."),
                         "move": ("Stay low.", "Through the back door.", "Nobody saw us.", "Going round."),
                         "attack": ("Now! Get them!", "Off our land!", "Surprise!", "Light them up!")},
    "militia_vehicle": {"select": ("She still runs.", "Fixed it myself.", "Got fuel for a day.", "What do you need?"),
                        "move": ("Hold on to something.", "Taking the farm road.", "If nothing falls off.", "Let's roll."),
                        "attack": ("Ram them if you have to!", "Give them the lot!", "This one's for the farm!", "Hit and run!")},
    "militia_pilot": {"select": ("Still in one piece.", "Dusting crops today?", "Wings are taped on.", "Go ahead, neighbor."),
                      "move": ("Over the tree line.", "Keeping low.", "There in a minute.", "Following the river."),
                      "attack": ("Bombs over the side!", "Coming in low!", "Special delivery!", "Watch this!")},
    "militia_naval": {"select": ("Nets are in.", "Nothing to declare.", "Boat's ready.", "Tide's with us."),
                      "move": ("Slipping out.", "No lights.", "I know a channel.", "Casting off."),
                      "attack": ("Gone fishing!", "Hole them!", "Up close!", "Give them the harpoon!")},
    "mirror_infantry": {"select": ("Which one of us?", "You see me.", "Masks on.", "I was here all along."),
                        "move": ("Look away.", "Already gone.", "Step by step.", "Nobody will notice."),
                        "attack": ("Now you see it.", "Shatter them.", "They never saw us.", "Curtain up.")},
    "mirror_vehicle": {"select": ("Reflection stable.", "Am I the real one?", "Light bends for us.", "Focus ready."),
                       "move": ("Shifting.", "Moving the image.", "Follow the wrong one.", "Refracting."),
                       "attack": ("Break the glass.", "Beam aligned.", "Real enough for you?", "Show them the truth.")},
    "mirror_pilot": {"select": ("Just a glint.", "Nothing on their radar.", "Silver and silent.", "Above the clouds."),
                     "move": ("Chasing the light.", "Fading out.", "New angle.", "Vanishing."),
                     "attack": ("Flash and gone.", "Out of the sun.", "Stars are falling.", "They look up too late.")},
    "mirror_naval": {"select": ("Mist is rising.", "Calm water.", "Only a ripple.", "Beneath the surface."),
                     "move": ("Drifting.", "Into the fog.", "Leaving no wake.", "Slowly now."),
                     "attack": ("Break the calm.", "Drown the image.", "Out of the mist.", "Focus the beam.")},
    "warlords_infantry": {"select": ("My blade is yours.", "Name my enemy.", "I do not kneel.", "Speak, my lord."),
                          "move": ("I go alone.", "Let them hear me.", "They will remember this.", "Without fear."),
                          "attack": ("Face me!", "For glory!", "Another trophy!", "Bring me their best!")},
    "warlords_vehicle": {"select": ("The champion listens.", "My name is known.", "The engine hungers.", "Sworn to you."),
                         "move": ("Make way.", "The ground will shake.", "I lead.", "Raise the banner."),
                         "attack": ("Kneel!", "None shall stand!", "I will break them!", "Their line ends here!")},
    "warlords_pilot": {"select": ("The sky is my hall.", "Undefeated.", "I hunt.", "Give me a rival."),
                       "move": ("On black wings.", "Storm with me.", "I am the wind.", "To the hunt."),
                       "attack": ("Fall before me!", "From the sun!", "Burn, all of you!", "The dragon strikes!")},
    "warlords_naval": {"select": ("The longship waits.", "Drums ready.", "The sea obeys.", "Oars and thunder."),
                       "move": ("Beat the drums.", "To the horizon.", "Through any storm.", "Raise the sails."),
                       "attack": ("Take their ship!", "Feed them to the deep!", "Raid!", "Let the kraken eat!")},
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

# What the announcer of a younger side says in its own way; everything else is as in EVA.
EVA_OWN = {
    "militia": {"construction_complete": "It stands. Mostly.", "unit_ready": "New volunteer.", "insufficient_funds": "We're broke.", "silos_needed": "No room left. Build a cache.",
                "low_power": "Lights are going out.", "power_restored": "Lights are back on.", "base_attack": "They found our home!", "harvester_attack": "They're after the tractor!",
                "building_lost": "We lost a building.", "unit_lost": "We lost one of ours.", "victory": "Our land is free.", "defeat": "Scatter! We try again tomorrow.",
                "cannot_build": "Not on that ground.", "battle_control": "Free radio, on the air."},
    "mirror": {"construction_complete": "The image is complete.", "unit_ready": "Another reflection is ready.", "low_power": "The light is fading.", "power_restored": "The light returns.",
               "base_attack": "They have found the real base.", "unit_lost": "That one was real.", "building_lost": "A mirror has shattered.", "victory": "They never knew what was real.",
               "defeat": "The illusion is broken.", "battle_control": "The show begins."},
    "warlords": {"construction_complete": "The hall is built.", "unit_ready": "A champion answers your call.", "insufficient_funds": "The treasury is empty.", "silos_needed": "The vaults are full.",
                 "low_power": "The fires burn low.", "power_restored": "The fires burn again.", "base_attack": "They dare attack our halls!", "harvester_attack": "They steal our tribute!",
                 "building_lost": "A hall has fallen.", "unit_lost": "A champion has fallen.", "victory": "Victory! Sing of this day.", "defeat": "Our banners have fallen.",
                 "cannot_build": "The ground refuses.", "battle_control": "Raise the banners."},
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
    for side in ("alliance", "dominion", "militia", "mirror", "warlords"):
        for key, s in {**EVA, **EVA_OWN.get(side, {})}.items():
            yield f"{side}_eva_{key}", f"{side}_eva", s


def render(name, who, text):
    speaker, pitch, speed = CAST[who]
    x = trim_silence(speak(speaker, text))
    x = shift(x, pitch, speed)
    return radio(x, rng(name), who.endswith("eva"))
