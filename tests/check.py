from PIL import Image
from pathlib import Path

for name in ["test","stress"]:
    path = Path("build") / (name + ".gif")
    im = Image.open(path)
    assert im.info["loop"] == 0 and im.size == (480,270)
    assert im.n_frames == (26 if name == "test" else 12)
    elapsed = 0
    for i in range(im.n_frames):
        im.seek(i)
        elapsed += im.info["duration"]
        rgb = im.convert("RGB")
        if name == "test":
            expected = Image.new("RGB", im.size, "#191925")
            if i:
                x = 20 + (i-1)*14
                expected.paste("#ff5864",(x,85,x+100,185))
            assert rgb.tobytes() == expected.tobytes(), i
        else:
            assert len(rgb.getcolors(256)) == min(256,2**(i+1))
    assert elapsed == (2900 if name == "test" else 1200)
    print(path, im.n_frames, elapsed, path.stat().st_size, "OK")
