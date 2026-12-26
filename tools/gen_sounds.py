# -*- coding: utf-8 -*-
"""Generate the release-safe JetForge sound effects (no sampled inputs).

All packaged WAVs are procedurally generated. At runtime RSE.cfg references
separately installed RocketSoundEnhancementDefault assets for six stock layers;
those assets are not copied into this repository or package. Local recordings
are deliberately not an input to the public build.
"""
import os
import wave
import runpy
import numpy as np
from gen_rotor_sounds import RATE, SIZE, t, band, order, save

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DST = os.path.join(ROOT, "GameData/JetForge/Sounds")
OUT_SR = RATE
FADE = .25

def loopify(x):
    """等功率交叉淡化：尾巴淡到开头，循环点听不出接缝。"""
    n = int(FADE * OUT_SR)
    head = x[:n].copy()
    tail = x[-n:].copy()
    t = np.linspace(0.0, np.pi / 2.0, n)
    mixed = head * np.sin(t) + tail * np.cos(t)
    y = np.concatenate([mixed, x[n:len(x) - n]])
    return y


def norm(x, peak=0.80):
    m = np.max(np.abs(x))
    if m < 1e-9:
        return x
    return x * (peak / m)


def write(name, x):
    x = loopify(norm(x))
    pcm = np.clip(x * 32767.0, -32768, 32767).astype("<i2")
    p = os.path.join(DST, name + ".wav")
    with wave.open(p, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(OUT_SR)
        w.writeframes(pcm.tobytes())
    lo = np.sum(np.abs(np.fft.rfft(x[:OUT_SR]))[:60] ** 2)
    hi = np.sum(np.abs(np.fft.rfft(x[:OUT_SR]))[200:] ** 2)
    print("  %-14s %6.2f s %7d B  低频/高频能量比 %8.1f" % (name, len(x) / OUT_SR, os.path.getsize(p), lo / max(hi, 1e-9)))


def crackle():
    """Irregular pressure fronts with a slower recovery. Original mono loop."""
    rng = np.random.default_rng(113)
    n = int((8 + FADE) * OUT_SR)
    x = np.zeros(n)
    t = np.arange(int(.027 * OUT_SR)) / OUT_SR
    # Vary burst density and rise time to avoid a repeated mechanical beat.
    for start in rng.integers(0, n, 250):
        amp = rng.uniform(.25, 1)
        for _ in range(rng.integers(4, 24)):
            pos = int(start + rng.exponential(.012) * OUT_SR) % n
            rise = rng.uniform(.000034, .00018)
            decay = rng.uniform(.00042, .0024)
            pulse = (1 - np.exp(-t / rise)) * np.exp(-t / decay)
            pulse -= .34 * (1 - np.exp(-t / decay)) * np.exp(-t / (3 * decay))
            length = min(len(t), n - pos)
            x[pos:pos+length] += amp * rng.uniform(.28, 1) * pulse[:length]
    # Suppress DC, sub-bass and brittle ultrasonic edges before looping.
    f = np.fft.rfftfreq(n, 1 / OUT_SR)
    x = np.fft.irfft(np.fft.rfft(x) * f**2 / (f**2 + 100**2) / (1 + (f / 8500)**4), n)
    write("jf_crackle", np.tanh(1.35 * x))



def main():
    os.makedirs(DST, exist_ok=True)
    # Distinct stationary beds for the fallback path and the additional wet/fan
    # roles. The plugin supplies the actual engine-dependent pitches and gains.
    save('air', .76*band(310,175)+.57*band(930,480)+.26*band(2350,1300))
    save('air2', (.50*band(460,220)+.69*band(1450,610)+.36*band(3900,1400))*(1+.10*band(18,9)))
    save('res250', .63*order(250,.30)+.23*order(500,.51)+.7*band(330,145))
    save('res50', .57*order(50,.21)+.27*order(100,.32)+.79*band(85,46))
    save('big180', .58*band(180,78)+.32*order(180,.37)+.50*band(370,205))
    save('whine', .61*order(2100,.35)+.27*order(4200,.62)+.66*band(2150,215))
    save('fan', .54*band(330,195)+.50*band(860,460)+.36*order(900,.74)+.19*band(2200,880))
    save('ab_roar', (.75*band(150,95)+.72*band(410,240)+.33*band(980,520))*(1+.13*band(21,11)))
    save('ab_screech', .49*order(1280,.76)+.29*order(1800,.64)+.78*band(2000,930)+.31*band(4200,1500))
    crackle()
    length = int(1.25*RATE)
    tt = t[:length]
    hiss = .66*band(310,165)[:length]+.53*band(1750,850)[:length]+.31*band(4350,1640)[:length]
    y = hiss*(1-np.exp(-tt/.010))*np.exp(-tt/.27)
    y *= np.clip((tt[-1]-tt)/.12,0,1)
    folder=os.path.join(DST,'Events'); os.makedirs(folder,exist_ok=True)
    with wave.open(os.path.join(folder,'jf_cutoff.wav'),'wb') as w:
        w.setparams((1,2,RATE,0,'NONE',''))
        w.writeframes((norm(y)*32767).astype('<i2').tobytes())
    # Independent deterministic rotor generator (blade, buzz, row, shear,
    # starter, rundown and valve).
    runpy.run_module('gen_rotor_sounds',run_name='__main__')


if __name__=='__main__':
    main()
