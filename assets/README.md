# Noodle · Road & Rail Tools

Open **index.html** after extracting the archive. It works offline. Select a logo colour or toolbar size and save the matching file, or browse the folders directly.

## Paradox Mods

| File | Pixels | Use |
| --- | --- | --- |
| Paradox-Mods/Thumbnail.png | 1024 × 576 | Wide listing thumbnail |
| Paradox-Mods/Square.png | 1024 × 1024 | Square listing or social cover |
| Paradox-Mods/Gallery.jpg | 1600 × 900 | Wide gallery artwork |
| Paradox-Mods/Banner.jpg | 1920 × 1080 | Wide display export |
| Source/Banner-Original.png | 1672 × 941 | Native-size banner |
| Source/Square-1280.png | 1280 × 1280 | Full square layout |

Choose the cover matching the uploader’s preview. The square layout keeps both chopsticks and the whole wordmark in frame. The 1920-wide JPEG scales up the original illustration. These are promotional images. Use actual gameplay captures for feature screenshots.

## In-game toolbar

Use **Toolbar/Noodle-Glyph-Small.svg** for a 40 px control when the game supplies the background. Its white artwork has transparent cutouts. **Toolbar/Noodle-Button-Small.svg** includes the blue background. Use just one of the two.

| Display width | SVG suffix | Detail |
| --- | --- | --- |
| 16–36 px | -Micro | Wider gaps, fewer broth details |
| 40–80 px | -Small | Larger eyes and smile |
| 96 px and up | No suffix | Full drawing |

Use the corresponding file from **Toolbar/PNG** for a fixed-size raster. There are 16 sizes per drawing from 16 to 1024 px. If you supply a higher-density texture, select the drawing by display size first. At 16 px the smile is subtle. Check the glyph against the actual in-game control and UI scale before releasing.

## Logos

**Logo/Colour** contains the shaded artwork as transparent PNGs. **Logo/Single-Colour** contains editable path-only SVGs and transparent PNGs in Ink, White and Gold. The Wordmark is the script alone. The Signature adds ROAD & RAIL TOOLS. Horizontal pairs the signature with the bowl. Use Bowl when the name is already visible nearby.

## Source artwork

[Source/Signature.svg](Source/Signature.svg) and [Source/Horizontal.svg](Source/Horizontal.svg) embed the original colour artwork. In the offline preview, choose **Colour** under **Logo artwork** to download either SVG.

[Source/Banner.svg](Source/Banner.svg) embeds the illustrated base and separates the tree clusters, turbine and trumpet into vector layers. [Source/Square.svg](Source/Square.svg) embeds the terrain, bowl and lettering separately. An SVG editor with filter support preserves the shadows. The PNGs show the intended appearance.

All four SVGs are self-contained. Each keeps ROAD & RAIL TOOLS in a separate group of outlined letters. You can move, resize or reshape the paths without installing a font.

**Source/Roads.svg** and **Source/Roads.png** contain only the transparent road and tree overlay. **Source/Backdrop.jpg** is a wide background with the junctions and no branding.

The optional **Source/Road-Geometry** folder contains the curve parameters, drawing code and checks. From that folder, use Node.js 22 or later to run `node verify.cjs` and `node export.cjs`. The second command writes a new **Roads-new.svg** in that folder. An optional output filename is accepted. Existing files are protected. To use a changed alignment, replace the corresponding group in a copy of the banner or square layout. The script draws the artwork only.

## Reference

Open **Reference/Overview.png** for a side-by-side view and **Reference/Toolbar-Sizes.png** at 100% for a size comparison. The six sRGB swatches in the offline preview are also provided in **Reference/Palette.gpl**.
