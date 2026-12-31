One photo for each kind of file, made by us: 256 by 128 points, red, green, blue and yellow
from left to right and from top to bottom.

- `telephone.heic` is like the photos of an iPhone: cut in tiles, on its side (to turn by 90° to
  the right), with the colours of Display P3. Made with `heif-enc --cut-tiles 64 --rotate-cw 90`.
- `wide.jpg` has the same colours and is on the same side, in its Exif.
- `camera.nef` is built like a RAW file: a TIFF on its side that holds a small grey picture, the
  lossless JPEG of a sensor, and the picture made by the camera.
- `web.avif` is on its side too. The others are upright, in sRGB.
