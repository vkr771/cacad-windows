# Third-party notices

cacad is licensed under the GNU General Public License v3.0 (see `LICENSE`). It includes or uses the following
third-party work, each under its own licence.

| Component | Use | Licence |
|---|---|---|
| [SkiaSharp](https://github.com/mono/SkiaSharp) | 2D graphics: every pixel of the island | MIT |
| [HarfBuzzSharp](https://github.com/mono/SkiaSharp) | Text shaping (lyrics in any script) | MIT |
| [Skia](https://skia.org) / [HarfBuzz](https://harfbuzz.github.io) (native, via the above) | Graphics engine, shaping engine | BSD-3-Clause / MIT ("Old MIT") |
| [System.Management](https://github.com/dotnet/runtime) | Hardware info (battery, devices) | MIT |
| [.NET runtime](https://github.com/dotnet/runtime) (bundled in the self-contained exe) | Runtime | MIT |
| [Geist and Geist Mono](https://github.com/vercel/geist-font) fonts (`src/Cacad.App/Assets/Fonts`) | Interface type | SIL Open Font License 1.1 (`src/Cacad.App/Assets/Fonts/OFL.txt`) |
| [Lucide](https://lucide.dev) icons (path data in `src/Cacad.App/Gfx/IconData.cs`) | Interface icons | ISC (licence text below) |

## Online services

cacad talks to these services. Nothing is sent unless the feature is on.

| Service | Feature | What is sent |
|---|---|---|
| [lrclib.net](https://lrclib.net) | Lyrics in the pill | The playing song's title, artist, album and length |
| [open-meteo.com](https://open-meteo.com) | Weather | Your approximate location (from Windows location, or the city you type) |
| [Google Gemini](https://ai.google.dev) | Chat and voice, only with your own key | Your messages, attached pictures, mic sound while you hold the button, and a little context (see the README) |
| [Wikipedia](https://www.wikipedia.org), [open.er-api.com](https://www.exchangerate-api.com), [gold-api.com](https://gold-api.com), [CoinGecko](https://www.coingecko.com), [dictionaryapi.dev](https://dictionaryapi.dev), [TheMealDB](https://www.themealdb.com), [flagcdn.com](https://flagcdn.com), YouTube, Google website icons | Chat lookups and their pictures | What you asked about |
| [github.com](https://github.com) | Updates | A request for the latest release of cacad |

All companion characters, surfaces, clock faces and other artwork in cacad are original and drawn in code.

## Lucide licence

```
ISC License

Copyright (c) 2026 Lucide Icons and Contributors

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

---

The following Lucide icons are derived from the Feather project:

airplay, alert-circle, alert-octagon, alert-triangle, aperture, arrow-down-circle, arrow-down-left, arrow-down-right, arrow-down, arrow-left-circle, arrow-left, arrow-right-circle, arrow-right, arrow-up-circle, arrow-up-left, arrow-up-right, arrow-up, at-sign, calendar, cast, check, chevron-down, chevron-left, chevron-right, chevron-up, chevrons-down, chevrons-left, chevrons-right, chevrons-up, circle, clipboard, clock, code, columns, command, compass, corner-down-left, corner-down-right, corner-left-down, corner-left-up, corner-right-down, corner-right-up, corner-up-left, corner-up-right, crosshair, database, divide-circle, divide-square, dollar-sign, download, external-link, feather, frown, hash, headphones, help-circle, info, italic, key, layout, life-buoy, link-2, link, loader, lock, log-in, log-out, maximize, meh, minimize, minimize-2, minus-circle, minus-square, minus, monitor, moon, more-horizontal, more-vertical, move, music, navigation-2, navigation, octagon, pause-circle, percent, plus-circle, plus-square, plus, power, radio, rss, search, server, share, shopping-bag, sidebar, smartphone, smile, square, table-2, tablet, target, terminal, trash-2, trash, triangle, tv, type, upload, x-circle, x-octagon, x-square, x, zoom-in, zoom-out

The MIT License (MIT) (for the icons listed above)

Copyright (c) 2013-present Cole Bemis

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
