"""Edit JetSoundsUpdated recordings (CC BY-NC 4.0); run last after base generators.
Requires numpy and soundfile. No original OGG is copied into GameData.
"""
from pathlib import Path
import os
import numpy as np
import soundfile as sf

root = Path(__file__).resolve().parents[1]
dst = root / "GameData/JetForge/Sounds"
source = Path(os.environ.get("JETFORGE_JETSOUNDS_DIR", str(root / "Sounds")))
rate = 44100
rng = np.random.default_rng(110316)


def unit(x):
    return (x - x.mean()) / max(x.std(), 1e-8)


def take(name, start, seconds, low, high, speed=1):
    x, sr = sf.read(source / (name + '.ogg'), always_2d=True)
    x = x.mean(1)
    # Filter in source time before changing the pitch reference.
    f = np.fft.rfftfreq(len(x), 1/sr)
    hp = 1 / (1 + (low / np.maximum(1, f))**6)
    lp = 1 / (1 + (f / high)**8)
    x = np.fft.irfft(np.fft.rfft(x) * hp * lp, len(x))
    pos = sr * (start + speed * np.arange(round(seconds * rate)) / rate)
    assert pos[-1] < len(x)
    return unit(np.interp(pos, np.arange(len(x)), x))


def loop(x, fade=.24):
    # Overlap the ends, then start on the original contiguous waveform.
    n = round(rate * fade)
    a = np.linspace(0, np.pi/2, n)
    return unit(np.r_[x[n:-n], x[-n:]*np.cos(a) + x[:n]*np.sin(a)])


def stationary(x):
    # Average spectra of short frames rather than repeating a recorded speed sweep.
    # Each FFT bin closes at the six-second wrap. Runtime shafts set the pitch.
    n = 4096
    frames = np.lib.stride_tricks.sliding_window_view(x, n)[::1024]
    mag = np.sqrt(np.mean(abs(np.fft.rfft(frames*np.hanning(n)))**2, axis=0))
    size = rate * 6
    mag = np.interp(np.linspace(0, n/2, size//2+1), np.arange(len(mag)), mag)
    return unit(np.fft.irfft(mag * np.exp(2j*np.pi*rng.random(len(mag)))))


def save(role, x, rms=.16):
    y = np.tanh(x * rms / x.std())
    assert np.isfinite(y).all() and abs(y).max() < .99
    sf.write(dst / (role + '.wav'), y, rate, subtype='PCM_16')
    print(role, round(len(y)/rate, 2), round(y.std(), 3), round(abs(y).max(), 3))


def transient(role, x, decay, rms):
    t = np.arange(len(x))/rate
    env = (1-np.exp(-t/.009)) * np.exp(-t/decay)
    env *= np.clip((t[-1]-t)/.065, 0, 1)
    save(role, x*env, rms)


if __name__ == '__main__':
    # Measured peaks: GE90 755 Hz; GE404 3269 Hz; Olympus 3874 Hz.
    # Align with EngineAcoustics reference frequencies before combining.
    save('jf_blade', loop(take('GE90_Running_High', .12, 2.4, 330, 4300, 1200/755)))
    fan = .78*take('CFM56_Running_High', .6, 3.6, 95, 1850)
    fan += .52*take('GE90_Running_Low', .04, 3.6, 95, 2200, .90)
    save('jf_fan', loop(fan), .18)
    row = take('GE404_Running_Low', .24, 3.87, 1200, 5550, 4200/3269)
    row += .72*stationary(take('RR_Olympus_Running_Low', .08, 1.95, 700, 5400, 4200/3874))[:len(row)]
    save('jf_row', loop(row))
    # Separate shaft-synchronous layers. Avoid a recorded pitch ramp sweeping
    # against the simulated shaft. Add low fan orders only to the inlet bed.
    motor = loop(take('RR_Olympus_Startup', 3.3, 5, 178, 2650))
    air = stationary(take('GE404_Startup', 1.4, 3.9, 900, 5300))
    save('jf_starter', .82*motor + .62*loop(air[:len(motor)+round(.24*rate)]))
    intake = loop(take('GE90_Startup', 1.45, 3.1, 80, 930))
    rush = stationary(take('CFM56_Startup', 1, 5.1, 130, 1750))
    save('jf_fanstart', intake + .67*loop(rush[:len(intake)+round(.24*rate)]))
    coast = stationary(take('GE404_Shutdown', 3, 3, 360, 5200))
    coast += .52*stationary(take('CFM56_Shutdown', .4, 1.6, 620, 3400))
    save('jf_rundown', coast)
    fan_coast = stationary(take('GE90_Shutdown', 2.3, 5.2, 85, 990))
    fan_coast += .43*stationary(take('GE90_Shutdown', 6, 3, 900, 3100))
    save('jf_fancoast', fan_coast)
    transient('jf_valve', take('GE404_Startup', .76, .62, 630, 7700), .22, .135)
    transient('Events/jf_cutoff', take('CFM56_Shutdown', .02, .92, 135, 5600), .38, .11)
