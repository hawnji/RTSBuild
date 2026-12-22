# Audio generator

Renders every effect, voice line and music track to `Assets/_Project/Resources/Audio`.

```
pip install numpy scipy
sudo apt-get install ffmpeg libttspico-utils flite
python3 build_audio.py                     # everything, about half a minute
python3 build_audio.py sfx --only cannon   # just these
```

* `sfx.py`: effects, with several variations each; the game picks one at random. Loops start with `loop_` or `amb_`.
* `voices.py`: unit replies and announcer lines. Edit the text there and rebuild.
* `music.py`: nine themes with key, tempo, chords and motif in one table.
* `dsp.py`: noise, filters, reverb and file output.

The speech programs are used as tools; only the rendered lines are part of the game.
