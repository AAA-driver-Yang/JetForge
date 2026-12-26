"""Build JetForge's periodic mono sources and starter transient using only NumPy."""
from pathlib import Path
import wave
import numpy as np

RATE = 44100
SIZE = RATE * 6
rng = np.random.default_rng(31015)
t = np.arange(SIZE) / RATE
f = np.fft.rfftfreq(SIZE, 1 / RATE)
out = Path(__file__).resolve().parents[1] / 'GameData/JetForge/Sounds'


def band(center, width):
    # Random phases in a periodic spectrum give a seamless join at sample zero.
    shape = np.exp(-.5 * ((f - center) / width)**2)
    shape *= np.minimum(f / max(center * .16, 1), 1)
    z = np.fft.irfft(shape * (rng.normal(size=len(f)) + 1j * rng.normal(size=len(f))))
    return z / z.std()


def order(hz, wobble):
    phase = 2*np.pi*t*hz + wobble*band(2, 1.3)
    return np.sin(phase + rng.uniform(-np.pi, np.pi))


def save(role, x):
    x -= x.mean()
    x *= .159 / x.std()
    x = np.tanh(x * 1.07)
    with wave.open(str(out / ('jf_' + role + '.wav')), 'wb') as w:
        w.setparams((1, 2, RATE, 0, 'NONE', ''))
        w.writeframes(np.round(x * 32767).astype('<i2').tobytes())


if __name__ == '__main__':
    # BPF and overtones ride a turbulent hump. Pitch 1 corresponds to 1200 Hz.
    fan = .65*order(1200, .19) + .28*order(2400, .33) + .09*order(3600, .6)
    fan += .43*band(1200, 48) + .22*band(2420, 126) + .57*band(720, 337)
    save('blade', fan * (1 + .056*band(12, 5)) + .4*band(260, 125))
    # Multiple pure tones, spaced by the rotational frequency, not the BPF.
    buzz = sum(rng.uniform(.05, 1) * np.exp(-((k-9)/9)**2)*order(k*80, .04*k)
               for k in range(2, 32))
    save('buzz', buzz*(1 + .11*band(7, 6)) + .8*band(600, 320))
    # Compressor row with two adjacent groups of blade tones, reference 4.2 kHz.
    row = .37*order(4200, .65) + .18*order(4560, 1.3) + .18*order(2100, .7)
    row += .55*band(4200, 97) + .42*band(4710, 240) + .56*band(3170, 1130)
    save('row', row * (1 + .07*band(23, 11)))
    # Small, fast jets have a pronounced tearing, broadband upper register.
    eddies = band(260, 150) + .64*band(690, 315)
    upper = .56*band(1700, 840) + .32*band(3860, 1740)
    save('shear', eddies*(1 + .14*band(16, 9)) + upper*(1 + .33*band(72, 48)))

    # Constant-speed beds. Runtime pitch and gain follow the actual shaft.
    motor = sum(g*order(k*156, .12*k) for k,g in [(1,.32),(3,.47),(6,.52),(12,.24)])
    save('starter', motor*(1 + .1*band(18,5)) + .65*band(780,390)
         + .37*band(2350,720) + .32*band(148,73))
    coast = .48*order(360,.32) + .25*order(1080,.65) + .2*order(2160,.7)
    save('rundown', coast + .57*band(432,154) + .65*band(1680,630)
         + .35*band(3400,1350)*(1+.18*band(15,4)))
    # Short pneumatic valve opening, without a baked-in speed ramp.
    valve = (band(1700,990)+.76*band(310,160)) * (1-np.exp(-t/.012))*np.exp(-t/.13)
    save('valve', valve[:int(RATE*.67)] * np.hanning(int(RATE*.67))**.35)
