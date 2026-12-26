"""Check JetForge FX bindings, optionally against a patched KSP installation."""
import re
import sys
from pathlib import Path

root = Path(__file__).resolve().parents[1]
data = root / "GameData" / "JetForge"


def read(path):
    return re.sub(r"//[^\n]*", "", path.read_text(encoding="utf-8-sig"))


def nodes(text, kind):
    for start in re.finditer(r"(?m)^\s*" + kind + r"\s*\{", text):
        depth = 1
        for brace in re.finditer("[{}]", text[start.end():]):
            depth += 1 if brace[0] == "{" else -1
            if depth == 0:
                yield text[start.end():start.end() + brace.start()]
                break
        else:
            raise ValueError("unclosed " + kind)


def values(text, key):
    return re.findall(r"(?m)^\s*" + key + r"\s*=\s*(\S+)", text)


def check(text, game=None, template_text=None):
    if template_text is None:
        template_text = read(data / "WaterfallTemplates.cfg")
    templates = {values(t, "templateName")[0]: set(values(t, "controllerName"))
                 for t in nodes(template_text, "EFFECTTEMPLATE")}
    for template in nodes(template_text, "EFFECTTEMPLATE"):
        kind = values(template, "templateName")[0]
        if "-Wet-" in kind:
            lengths = {values(e, "name")[0]: float(values(e, "scaleOffset")[0].split(",")[1])
                       for e in nodes(template, "EFFECT")}
            assert lengths["plume"] == (4.8 if "-Fan-" in kind else 5.6), kind
            assert lengths["plume-core"] < lengths["edgePlume"] < lengths["plume"], kind
    for effect in nodes(template_text, "EFFECT"):
        name = values(effect, "name")[0]
        z = float(values(effect, "positionOffset")[0].split(",")[2])
        radius, length, _ = map(float, values(effect, "scaleOffset")[0].split(","))
        if name in ("core", "edgeCore"):
            assert -.26 <= z < 0 and -.02 <= z + 1.15 * length <= 0, name
        elif name in ("edgePlume", "plume"):
            assert z == 0 and .35 < radius <= .400 and radius * .84 / .35 <= .961, name
        elif name in ("plume-core", "exitSmoke", "refraction"):
            assert -.05 <= z <= 0 and (name == "refraction" or radius <= .35), name
    modules = list(nodes(text, "MODULE"))
    wf = [m for m in modules if values(m, "name")[0] == "ModuleWaterfallFX"]
    assert len(wf) == len(templates) == 9
    assert len({values(m, "moduleID")[0] for m in wf}) == 9
    assert {values(m, "templateName")[0] for m in wf} == set(templates)
    for m in wf:
        name = values(m, "templateName")[0]
        assert values(m, "overrideParentTransform") == ["JetForgeExhaust"], name
        template, = nodes(m, "TEMPLATE")
        for offset in ("position", "rotation"):
            assert values(template, offset) == ["0,0,0"], (name, offset)
        assert values(m, "engineID") == ["JetForge", "JetForge"], name
        controllers = {values(c, "name")[0]: values(c, "linkedTo")[0]
                       for c in nodes(m, "CONTROLLER")}
        assert templates[name] <= controllers.keys(), name
        assert controllers["mach"] == "mach" and controllers["throttle"] == "throttle", name
    rse, = [m for m in modules if values(m, "name")[0] == "RSE_Engines"]
    for event in ("Engage", "Disengage", "Flameout"):
        block, = nodes(rse, event)
        layer, = nodes(block, "SOUNDLAYER")
        assert values(layer, "loop") in ([], ["false"], ["False"]), event
        clips = values(layer, "audioClip")
        assert clips, event
        for clip in clips:
            if game or clip.startswith("JetForge/"):
                path = (game or root / "GameData") / clip
                assert Path(str(path) + ".wav").is_file(), clip
    group, = [g for g in nodes(rse, "SOUNDLAYERGROUP") if values(g, "name")[0] == "JetForge"]
    layers = list(nodes(group, "SOUNDLAYER"))
    source = read(root / "KSP/Source/FX/JetForgeSound.cs")
    roles = set(re.findall(r'\{ "([^"]+)", "[a-z0-9_]+" \}', source))
    assert len(layers) == len(roles) == 16
    assert {values(l, "name")[0] for l in layers} == roles
    for layer in layers:
        clip, = values(layer, "audioClip")
        for key in ("pitchFC", "volumeFC"):
            assert len(list(nodes(layer, key))) == 1, clip
        path = game / clip if game else root / "GameData" / clip
        if game or clip.startswith("JetForge/"):
            assert any(Path(str(path) + ext).exists() for ext in (".wav", ".ogg")), clip
    print("PASS 9 Waterfall templates, 16 RSE loops and 3 RSE events", game or "source")


if __name__ == "__main__":
    check(read(data / "Waterfall.cfg") + read(data / "RSE.cfg"))
    if len(sys.argv) > 1:
        game = Path(sys.argv[1]) / "GameData"
        cache = read(game / "ModuleManager.ConfigCache")
        start = cache.index("name = JetForgeEngine\n")
        templates = "\n".join(re.findall(
            r"(?ms)^\s*parentUrl = JetForge/WaterfallTemplates\.cfg\n(.*?)^\}", cache))
        check(cache[start:cache.index("\n}", start)], game, templates)
