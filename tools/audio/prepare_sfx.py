# Turns downloaded sound files (art_src/sfx/source/) into the game's sound effects
# (sound/sfx/<key>.ogg, see docs/SOUND_LIST.md): trims silence, cuts to a maximum length with a
# fade-out, matches loudness and writes Ogg Vorbis.
#
#   python tools/audio/prepare_sfx.py            (every entry in SOUNDS)
#   python tools/audio/prepare_sfx.py block      (only entries whose key starts with "block")
#
# Needs: pip install soundfile numpy
import os, sys
import numpy as np
import soundfile as sf

SRC = 'art_src/sfx/source'
OUT = 'sound/sfx'
RATE = 44100

# Loudness targets (RMS of the loud part, dBFS). Peaks are kept under PEAK_DB.
LEVEL = {
    'ui': -26.0,      # clicks, selection: quiet, heard all the time
    'hit': -18.0,     # hits, blocks, deaths
    'spell': -20.0,   # spells and effects
    'fanfare': -21.0, # horns, level up, quest complete, victory
}
PEAK_DB = -1.0

# (source file, key, level, max seconds or None, [start, end] seconds inside the source or None)
# A source with several separate sounds in it (block.wav: 4 hits) is split with "split": the
# pieces become <key>_1, <key>_2...
SOUNDS = [
    ('BettleStart.wav', 'battle_start', 'fanfare', 5.0, None),
    ('block.wav', 'block', 'hit', None, 'split'),
    ('Fire impact 1.wav', 'fire_hit', 'spell', 2.0, None),
    ('Healing Full.wav', 'heal', 'spell', 2.5, None),
    ('HitBlade.wav', 'hit_blade', 'hit', None, None),
    ('humanDeath.wav', 'death_flesh', 'hit', None, None),
    ('Ice attack 2.wav', 'frost_hit', 'spell', None, None),
    ('Ice attack 2.wav', 'freeze', 'spell', None, None),
    ('LevelUp.wav', 'level_up', 'fanfare', None, None),
    ('QuestComplited.wav', 'quest_complete', 'fanfare', 3.5, None),
    ('UnitSelect.ogg', 'unit_select', 'ui', None, None),
    ('monsterDeath.wav', 'death_beast', 'hit', None, None),
    # Clip 2 of EndOfBattleSound.mp3, picked by the user for both outcomes
    ('WinAndLoseSound.ogg', 'battle_victory', 'fanfare', None, None),
    ('WinAndLoseSound.ogg', 'battle_defeat', 'fanfare', None, None),
]

SILENCE_DB = -50.0   # below this counts as silence when trimming
FADE_IN = 0.003
FADE_OUT = 0.25      # used when a sound is cut short


def db(x):
    return 20 * np.log10(np.maximum(x, 1e-9))


def load(name):
    audio, rate = sf.read(os.path.join(SRC, name), always_2d=True, dtype='float64')
    if audio.shape[1] == 1:
        audio = np.repeat(audio, 2, axis=1)
    audio = audio[:, :2]
    if rate != RATE:
        # Linear resampling is enough for short effects
        n = int(round(len(audio) * RATE / rate))
        x = np.linspace(0, len(audio) - 1, n)
        audio = np.stack([np.interp(x, np.arange(len(audio)), audio[:, c]) for c in range(2)], axis=1)
    return audio


def envelope(audio, window=0.01):
    w = max(1, int(RATE * window))
    peak = np.abs(audio).max(axis=1)
    return np.array([peak[i:i + w].max() for i in range(0, len(peak), w)]), w


def trim(audio):
    env, w = envelope(audio)
    loud = np.where(db(env) > SILENCE_DB)[0]
    if len(loud) == 0:
        return audio
    start = max(0, loud[0] * w - int(0.005 * RATE))
    end = min(len(audio), (loud[-1] + 1) * w + int(0.02 * RATE))
    return audio[start:end]


def split(audio, min_gap=0.15):
    # Separate sounds divided by at least min_gap seconds of silence
    env, w = envelope(audio)
    loud = db(env) > SILENCE_DB + 10
    pieces, start, quiet = [], None, 0
    for i, flag in enumerate(loud):
        if flag:
            start = i if start is None else start
            quiet = 0
        elif start is not None:
            quiet += 1
            if quiet * w / RATE >= min_gap:
                pieces.append(audio[start * w:(i + 1) * w])
                start, quiet = None, 0
    if start is not None:
        pieces.append(audio[start * w:])
    return [trim(p) for p in pieces if len(p) > RATE * 0.03]


def fade(audio, max_seconds):
    audio = audio.copy()
    n_in = min(len(audio), int(FADE_IN * RATE))
    audio[:n_in] *= np.linspace(0, 1, n_in)[:, None]
    if max_seconds and len(audio) > max_seconds * RATE:
        audio = audio[:int(max_seconds * RATE)]
        n_out = min(len(audio), int(FADE_OUT * RATE))
        audio[-n_out:] *= np.linspace(1, 0, n_out)[:, None] ** 2
    else:
        n_out = min(len(audio), int(0.01 * RATE))
        audio[-n_out:] *= np.linspace(1, 0, n_out)[:, None]
    return audio


def level(audio, target_db):
    # RMS over the loudest 50 ms windows (so a long tail doesn't make a sound read quieter)
    w = int(0.05 * RATE)
    rms = [np.sqrt((audio[i:i + w] ** 2).mean()) for i in range(0, max(1, len(audio) - w), w // 2)]
    loud = np.sort(rms)[-max(1, len(rms) // 4):].mean()
    gain = 10 ** ((target_db - db(loud)) / 20)
    peak = np.abs(audio).max() * gain
    limit = 10 ** (PEAK_DB / 20)
    if peak > limit:
        gain *= limit / peak
    return audio * gain


def write(key, audio, level_name, max_seconds):
    audio = level(fade(audio, max_seconds), LEVEL[level_name])
    path = os.path.join(OUT, key + '.ogg')
    # Written in blocks: libsndfile's Vorbis encoder can crash on one big write
    with sf.SoundFile(path, 'w', RATE, 2, format='OGG', subtype='VORBIS') as out:
        for i in range(0, len(audio), 4096):
            out.write(audio[i:i + 4096].astype(np.float32))
    print(f'{key:20s} {len(audio) / RATE:5.2f}s  peak {db(np.abs(audio).max()):6.1f} dB')


def main():
    only = sys.argv[1:]
    os.makedirs(OUT, exist_ok=True)
    for source, key, level_name, max_seconds, cut in SOUNDS:
        if only and not any(key.startswith(o) for o in only):
            continue
        audio = load(source)
        if cut == 'split':
            for i, piece in enumerate(split(audio), 1):
                write(f'{key}_{i}', piece, level_name, max_seconds)
        else:
            if cut:
                audio = audio[int(cut[0] * RATE):int(cut[1] * RATE)]
            write(key, trim(audio), level_name, max_seconds)


if __name__ == '__main__':
    main()
