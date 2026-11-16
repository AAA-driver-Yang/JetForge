import wave, numpy as np, os
d = "../GameData/JetForge/Sounds"
for f in ["jet_rumble","turbine_whine","ab_roar"]:
    p = os.path.join(d, f+".wav")
    with wave.open(p,"rb") as w:
        n = w.getnframes(); sr = w.getframerate()
        x = np.frombuffer(w.readframes(n), dtype="<i2").astype(np.float64)/32767.0
    sp = np.abs(np.fft.rfft(x*np.hanning(len(x))))
    fr = np.fft.rfftfreq(len(x), 1.0/sr)
    lo = sp[(fr>30)&(fr<300)].sum(); mid = sp[(fr>300)&(fr<2000)].sum(); hi = sp[fr>2000].sum()
    peak = fr[np.argmax(sp)]
    # 循环接缝：首尾各 128 样本的差
    seam = float(np.max(np.abs(x[:128]-x[-128:])))
    print("%-14s sr=%d dur=%.2fs peak_bin=%6.0fHz 能量 L/M/H=%.2f/%.2f/%.2f 接缝差=%.4f" % (f, sr, n/sr, peak, lo, mid, hi, seam))
