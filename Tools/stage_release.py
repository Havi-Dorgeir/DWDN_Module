"""Build a fresh runtime tree. Run from the repository root with Python 3.11+."""
import hashlib
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import xml.etree.ElementTree as ET

PACK = "49a0c50cb850787ca1a944a0d15aa348669d291d7598fd9182b75968a19f77d1"
EDITOR = "a84f10dafb9da50958bb711182ec9629145a35f22f88b6588ede37a23984eb74"
NATIVE = set("arrow_bl_f bolt_bl_c bow_roman_a crossbow_e drinking_horn musical_instrument_oud throwing_stone vlandian_blade_9".split())


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").digest()


def require(condition, message):
    if not condition:
        raise SystemExit(str(message))


def copy(source, stage):
    require(source.is_file() and not any(p.is_symlink() for p in (source, *source.parents)), source)
    with source.open("rb") as stream:
        head = stream.read(128)
        require(head and not head.startswith(b"version https://git-lfs.github.com/spec/"), source)
    target = stage / source
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)


def resources(path):
    # TPAC v2 table, same segment layout as Build-LuteClips.ps1.
    with path.open("rb") as reader:
        magic, version, count, size = struct.unpack("<4sI16xII4x", reader.read(36))
        require(magic == b"TPAC" and version == 2, path)
        data = reader.read(size)
    offset = 0
    for _ in range(count):
        kind, guid, length = struct.unpack_from("<16s16s4xI", data, offset)
        offset += 40
        name = data[offset:offset + length].decode()
        offset += length
        length = struct.unpack_from("<Q", data, offset)[0]
        metadata = data[offset + 8:offset + 8 + length]
        offset += length + 16
        segments = struct.unpack_from("<I", data, offset)[0]
        offset += 4
        for _ in range(segments):
            start, stored = struct.unpack_from("<Q8xQ", data, offset)
            require(start >= size + 36 and stored and start + stored <= path.stat().st_size, name)
            offset += 69
        offset += 4 + 48 * struct.unpack_from("<I", data, offset)[0]
        yield kind.hex(), guid, name, metadata, segments
    require(offset == len(data), path)


def verify_pack(path):
    mesh = "978b8fa07c19ea4bb95b53846cae834e"
    material = "9313b01d0269194f83bab37a39830717"
    texture = "cbcb74c91c5ff6499a322b5b6c92c2e8"
    rows = list(resources(path))
    require(len({row[1] for row in rows}) == len(rows), "Duplicate resource GUID")
    materials = {guid for kind, guid, *_ in rows if kind == material}
    materials.add(bytes.fromhex("9bb1f31bec88b747a5845ab026d168c1"))  # Native cloak_fur_c
    textures = {guid for kind, guid, *_ in rows if kind == texture}
    names = set()
    for kind, guid, name, data, segments in rows:
        if kind == mesh:
            require(segments and any(m in data for m in materials), f"Missing material: {name}")
            names.add(name)
        elif kind == material and name != "dwdn_banner11":  # uses team colours
            require(any(t in data for t in textures), f"Missing texture: {name}")
        elif kind == texture:
            require(segments, f"Missing texture data: {name}")
    print(f"{len(names)} models, {len(materials)-1} materials, {len(textures)} textures")
    return names


def stage_release(stage):
    stage.mkdir(parents=True, exist_ok=False)
    editor = hashlib.sha256()
    for path in sorted(Path("Assets").rglob("*.tpac"), key=lambda p: p.as_posix()):
        editor.update(path.as_posix().encode() + digest(path))
    require(editor.hexdigest() == EDITOR, "Editor resources changed. Re-export and verify pack0 before updating both pins.")
    pack = Path("AssetPackages/pack0.tpac")
    target = stage / pack
    if pack.is_file():
        copy(pack, stage)
    else:
        target.parent.mkdir(parents=True)
        subprocess.run(["curl", "-fsSL", "--retry", "3", "--max-time", "1800",
                        "https://github.com/Havi-Dorgeir/DWDN_Module/releases/download/"
                        f"build-input-pack0-{PACK[:8]}/pack0.tpac", "-o", str(target)], check=True)
    require(digest(target).hex() == PACK, "Unexpected pack0 digest")

    required = set(map(Path, [
        "SubModule.xml", "splash.bmp", "AssetPackages/dwdn_lute_clips.tpac",
        "Shaders/D3D11/shader_mapping.bin", "Shaders/D3D11/compressed_shader_cache.sack",
        "bin/Win64_Shipping_Client/DWDN_Script.dll",
        "bin/Win64_Shipping_Server/DWDN_Script.Server.dll",
        "bin/Linux64_Shipping_Server/DWDN_Script.Server.dll",
        "GUI/SpriteData.xml", "GUI/SpriteSheets/dwdn_faction/dwdn_faction_1.png",
        "ModuleData/artillery_config.xml", "ModuleData/dwdn_loadouts.xml",
        "ModuleData/action_sets.xml", "ModuleData/action_types.xml", "ModuleData/module_sounds.xml",
    ]))
    for i in range(1, 4):
        required.add(Path(f"GUI/SpriteSheets/dwdn_loading/dwdn_screen_load_{i}.png"))
    for entry in ET.parse("SubModule.xml").iter("XmlName"):
        path = Path("ModuleData") / entry.attrib["path"]
        if path.is_dir():
            contents = list(path.glob("*.xml"))
            require(contents, path)
            required.update(contents)
        else:
            required.add(path.with_suffix(".xml"))
    for sound in ET.parse("ModuleData/module_sounds.xml").iter("module_sound"):
        required.add(Path("ModuleSounds") / sound.attrib["path"])
    for category in ET.parse("GUI/SpriteData.xml").iter("SpriteCategory"):
        name = category.findtext("Name")
        for i in range(1, int(category.findtext("SpriteSheetCount")) + 1):
            required.add(Path(f"GUI/SpriteSheets/{name}/{name}_{i}.png"))
    for pattern in ["ModuleData/Audio/midi/*/*.mid", "GUI/Prefabs/*.xml"]:
        required.update(Path(".").glob(pattern))
    meshes = verify_pack(target)
    clips = {row[2] for row in resources(Path("AssetPackages/dwdn_lute_clips.tpac"))}
    for action in ET.parse("ModuleData/action_sets.xml").iter("action"):
        animation = action.get("animation", "")
        if animation.startswith("dwdn_lute_"):
            require(animation in clips, animation)
    for path in sorted(required):
        require(not path.is_absolute() and ".." not in path.parts, path)
        copy(path, stage)
        if path.parent.name == "mpitems" or path.name == "crafting_pieces.xml":
            for node in ET.parse(path).iter():
                mesh = node.get("mesh")
                require(not mesh or mesh in meshes or mesh in NATIVE, f"{path}: missing mesh {mesh}")
    print(f"{1 + len(required)} runtime files")


if __name__ == "__main__":
    stage_release(Path(sys.argv[1]))
