# BG3 virtual textures (Granite GTS/GTP) — where the reader is stuck

Handoff note for an outside expert. Everything below is measured against a real BG3 install, not assumed.

## Context

We are writing an s&box game mount (`BaldursGate3/`) that reads Baldur's Gate 3's `Data/*.pak`
(LSPK v18, LZ4 — already solved), converts GR2 models to s&box models (solved: BitKnit2 + 64-bit GR2),
and now needs **virtual texture** support: most BG3 albedo/normal/roughness maps are not DDS, they are
Graphine Granite tile sets. Without this, characters, creatures, barrels and most props render as
untextured clay.

Runtime constraints: the mount sandbox only allows a small API subset. We cannot use BC7/BCn decoder
libraries; the engine exposes `Sandbox.Mounting.TextureLoader.FromDds(ReadOnlySpan<byte>)`, which we
believe handles DXT1/DXT3/DXT5 (+DX10 variants). So the plan is: decode tiles → assemble BC3 blocks →
wrap in a DDS header → `TextureLoader.FromDds`.

Relevant repo files:

- `BaldursGate3/Code/Formats/Granite/GraniteTileSet.cs` — GTS parser (written, validated, see below)
- `BaldursGate3/Code/Formats/LsfFile.cs` — LSOF parser (works; used to map a model's material → GTex hash)
- `BaldursGate3/Code/Pak/LspkArchive.cs` — pak reader
- `BaldursGate3/Code/GameMount.cs` — texture lookup / material assembly
- `BaldursGate3/Assets/shaders/bg3.shader` — PBR shader already consuming g_tColor/g_tNormal/g_tPhysical

## Files on disk

Steam install root: `S:\Program Files\Steam\steamapps\common\Baldurs Gate 3\Data\`

- `VirtualTextures.pak` (4 GB, split into 4 parts, LSPK v18, not solid): 12,974 `.gtp`, 16 `.gts`
- `Textures.pak`: 8,413 `.dds` — masks/normals/physical/clearcoat, not albedo for VT assets
- `LowTex.pak`: 5,991 files, **solid** LSPK, only low-res masks; no help
- `Models.pak`: 131k `.GR2`

A merged material file (LSOF) maps a model to a GTex hash. Example, tome:

- LSF node attribute `GTexFileName` = `aa06442281876acb524a0c992d0888aa`
- page file for it: `Generated/Public/VirtualTextures/Albedo_Normal_Physical_a_aa06442281876acb524a0c992d0888aa.gtp`
  (file size 4,194,304 = 4 × 1 MiB pages)

That GTex is our oracle: the same asset also ships `BOOK_Tome_Thayan_Necromancy_A_BM.DDS`, so a correct
VT decode should reproduce those pixels.

## GTS (`GRPG`) — decoded and validated

`Albedo_Normal_Physical_a.gts`, 83,886,080 bytes. Header fields we read (little endian, packed):

| Field | Value |
| --- | --- |
| magic | `GRPG` |
| version | 5 |
| guid | 16 bytes @0x0C |
| numLayers | 3 @0x1C |
| layersOffset (u64) | 192 @0x20 |
| numLevels | 10 @0x28 |
| levelsOffset (u64) | 4,194,516 @0x2C |
| tileWidth / tileHeight / tileBorder | 144 / 144 / 8 @0x34,0x38,0x3C |
| numFlatTileInfos | 309,999 @0x44 |
| flatTileInfoOffset (u64) | 79,976,922 @0x48 |
| numPackedTileIDs | 334,606 @0x58 |
| packedTileIDsOffset (u64) | 78,638,498 @0x5C |
| pageSize | 1,048,576 @0x80 |
| numPageFiles | 840 @0x84 |
| pageFileMetadataOffset (u64) | 4,423,736 @0x88 |
| fourCCListSize | 4,120,544 @0x90 |
| fourCCListOffset (u64) | 4,873,976 @0x94 |
| parameterBlockCount | 3,125 @0x9C |
| parameterBlockOffset (u64) | 4,194,676 @0xA0 |
| thumbnailsOffset (u64) | 78,538,730 @0xA8 |

Layer entries (8 bytes each @192): `{(dataType=1, default=0xffffffff), (8, 0xffffffff), (8, 0xffffffff)}`
— layer 0 Albedo (RGBA sRGB), layers 1/2 8-bit-per-channel data.

Level entries (16 bytes each @4,194,516): `{u32 tilesX, u32 tilesY, u64 flatIndexArrayOffset}`.
Values: level0 512×512 @216, level1 256×256 @3,145,944, level2 128×128 @3,932,376, … level9.

The level grid stores **one u32 per layer per tile**: count = `tilesX * tilesY * numLayers`
(level0: 512·512·3·4 = 3,145,728 bytes, which is exactly `level1Offset - level0Offset` = 3,145,728).
Verified round-trip:

```
level0 tile (x=10,y=10), layer0 -> grid value 12599
flatTile[12599] = { pageFileIndex, pageIndex, chunkIndex, d, packedTileIndex }
packedTile[..]   = { layer=0, level=0, x=10, y=10 }   (bitfields: layer bits0-3, level bits4-7, y bits8-19, x bits20-31)
```

FlatTileInfo layout used (12 bytes): `u16 pageFileIndex, u16 pageIndex, u16 chunkIndex, u16 d, u32 packedTileIndex`.
PackedTileID: `u32 = layer | level<<4 | y<<8 | x<<20`.

Page file records are 536 bytes (validated, names decode correctly):
`{ char16 name[512]; u32 numPages; guid checksum[16]; u32 f(=2) }`.

Parameter blocks: 20-byte entries at `parameterBlockOffset`: `{u32 id, u32 codec, u32 size, u64 infoOffset}`.
`codec` is 9 for all of them here; `infoOffset` points into the file. A block's bytes contain the ASCII
strings `"BC3 "` and `"lz77"` / `"fastlz0.1.0"`, which is why we assume *BC3 payloads packed with an LZ
layer*.

Not yet decoded: the **FourCC list** at 4,873,976 (4.1 MB) that must map each GTex hash to a
`{name, x, y, width, height}` rect in the virtual atlas, and the thumbnail table at 78,538,730
(2,771 entries; first entry parsed as guid + offset 8,994,520 + size 12,800 but the entry stride
afterwards does not line up, so the record layout there is also unverified).

## GTP (`GRAP`) — page header and chunk table, then we are stuck

`tome.gtp` = 4,194,304 bytes (4 pages of 1 MiB).

Bytes 0..23: `GR AP 04 00 00 00 <16-byte guid>`.

At +24: `u32 chunkCount = 62`, then `chunkCount × u32` offsets **relative to the page start**:
`276, 13556, 33243, 45898, 59571, 79738, 92886, 106618, 126912, 140142, …`

At offset 276 (first chunk):

```
09 00 00 00   ac 80 ff 67   d4 33 00 00   02 ff ff 00 60 00 04 84 69 83 69 aa 20 00 e0 0f ...
```

Interpreted as `{u32 codec = 9, u32 paramBlockId = 0x67ff80ac, u32 size = 0x33d4 = 13268}`, payload
starts at +288 with `0x02` — which looks like a fastlz level-2 stream byte, but `paramBlockId` is
implausible: GTS parameter block ids are small indices (0, 1, 2, …) and there are 3,125 of them, so
`0x67ff80ac` is not an index. Either the chunk header has a different field order/width, offsets are
biased (we tried +24/+28/+32/+36/+40 — all produce garbage), or the page has a per-page header we are
skipping.

Expected uncompressed size for one 144×144 BC3 tile: `16 * ceil(144/4)^2 = 20,736` bytes (tile includes
an 8-texel border; interior 128×128).

Attempted decompression: hand-written fastlz level-2 decoder on the payload at 288.
Result: index-out-of-range on a match distance before reaching 20,736 bytes.
Tried variants (level 1; literal-run handling; `(ctrl>>5)-1` then `+3` matches) — no variant produced
exactly 20,736 bytes.

Also unresolved: whether the payload is really fastlz, or Larian's own "lz77" (the parameter blocks name
both `"lz77"` and `"fastlz0.1.0"`), or LZ4 block (we have an LZ4 block decoder already and can test),
or fastlz with an extra framing header.

## Repro (small python, given `tome.gtp` extracted from the pak)

```python
import struct
d = open("tome.gtp","rb").read()
assert d[:4] == b"GRAP"
n = struct.unpack_from("<I", d, 24)[0]
offs = struct.unpack_from("<%dI" % n, d, 28)      # [276, 13556, 33243, ...]
o = offs[0]
codec, param, size = struct.unpack_from("<III", d, o)   # (9, 0x67ff80ac, 13268)
payload = d[o+12:o+12+size]
# payload[0] == 0x02
```

`tome.gtp` can be produced with the repo's own pak reader (`BaldursGate3/Code/Pak/LspkArchive.cs`)
from `VirtualTextures.pak`, entry containing `_aa06442281876acb524a0c992d0888aa.gtp`.

## Specific questions for an expert

1. **GTP chunk header**: correct layout? Is `{codec, parameterBlockId, size}` right, and what is the
   actual encoding of `parameterBlockId` (index into the GTS block table, or a hash/offset)? Is there a
   per-page header before the chunk-offset table, and are chunk offsets relative to page start or to
   data start?
2. **Tile payload codec**: for parameter blocks naming `"BC3 "` + `"lz77"`/`"fastlz0.1.0"`, what exactly
   is the stream? fastlz level 1/2 with the level byte first, a Larian lz77 variant, or fastlz applied
   to the BC3 blocks with an extra length prefix? Does one chunk contain one tile, or several?
3. **Tile geometry**: 144×144 with border 8 — is the payload 144×144 BC3 (20,736 bytes) or interior
   128×128 plus separate border data? Are lower mips embedded in the same chunk or separate tiles
   (the level grid says separate: level 1..9)?
4. **GTex rect table (FourCC list)**: layout of the 4.1 MB list at `fourCCListOffset`, and how a GTex
   hash (`GTexFileName`, 32 hex chars) resolves to `{x, y, width, height}` in the atlas. Also the
   thumbnail record layout at `thumbnailsOffset` (2,771 entries) if it is easier.
5. **Assembly semantics**: given a GTex rect in pixels and the level-tile grid, what is the correct
   tile coordinate mapping (is `x,y` in the PACKED tile the global atlas tile coordinate, and is the
   grid index `y*tilesX+x`, or has the atlas been shuffled per the Granite "access pattern order" the
   whitepaper mentions)?

## What already works (do not re-debug)

- LSPK v18 reading, including split parts; LZ4 block decoder.
- GR2 container (64-bit, two magics) + BitKnit2 compression; model/skeleton/vertices/indices; LOD
  filtering; authored QTangent normals/tangents; PBR material with DDS maps.
- LSOF (LSF) v2 parser: strings/nodes/attributes/values; used to read `SourceFile` DDS maps and
  `GTexFileName`.
- GTS header/layers/levels/page files/parameter blocks/flat+packed tile indirection (validated as
  described above).

## Acceptance oracle

The tome's GTex must compose to something matching
`Generated/Public/Shared/Assets/Books/Tomes/BOOK_Tome_Thayan_Necromancy_ABC/Resources/BOOK_Tome_Thayan_Necromancy_A_BM.DDS`
(same asset, albedo). A decode that does not reproduce that texture is wrong, even if it "looks like"
an image.
