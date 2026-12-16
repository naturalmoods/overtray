# Third-party notices

Overtray is MIT licensed (see `LICENSE`). It uses or adapts the following
projects. The full license text of each MIT project is reproduced below, unchanged; the
font's license ships next to it.

| Project | Used for | License |
|---|---|---|
| [PhoneBox](https://github.com/ersinkoc/phonebox) | `ControlDeck.Native.cs` is the base of the audio device list and `IPolicyConfig` switching; `PushStore.cs` and `NotificationBridge.cs` informed the event-queue and logging patterns (code rewritten). | MIT |
| [NAudio](https://github.com/naudio/NAudio) (NuGet: `NAudio.Wasapi`) | Windows Core Audio device enumeration and notifications. | MIT |
| [QRCoder](https://github.com/Shane32/QRCoder) (NuGet: `QRCoder`) | Pairing QR code generation. | MIT |
| [Geist](https://github.com/vercel/geist-font) (npm: `geist`) | Phone page typefaces, `wwwroot/fonts/Geist-Variable.woff2` and `GeistMono-Variable.woff2`. | SIL OFL 1.1 |
| [Phosphor Icons](https://github.com/phosphor-icons/core) (npm: `@phosphor-icons/core`) | Phone page icons (audio output, show desktop, screen off, and the CPU, RAM, GPU and network icons of the top bar; Regular weight), inlined as SVG paths in `wwwroot/index.html`. | MIT |

## PhoneBox

Source: https://github.com/ersinkoc/phonebox

Copyright line from https://raw.githubusercontent.com/ersinkoc/phonebox/main/LICENSE

```text
MIT License

Copyright (c) 2026 Ersin KOÇ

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

## NAudio

Source: https://github.com/naudio/NAudio

Copyright line from https://raw.githubusercontent.com/naudio/NAudio/master/license.txt

```text
Copyright 2020 Mark Heath

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## QRCoder

Source: https://github.com/Shane32/QRCoder

Copyright lines from https://raw.githubusercontent.com/Shane32/QRCoder/master/LICENSE.txt

```text
The MIT License (MIT)

Copyright (c) 2013-2025 Raffael Herrmann
Copyright (c) 2024-2025 Shane Krueger

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## Geist

Source: https://github.com/vercel/geist-font

Copyright (c) 2023 Vercel, in collaboration with basement.studio. Licensed under the SIL
Open Font License, Version 1.1. The full license text is in
`src/Overtray.App/wwwroot/fonts/Geist-OFL.txt` and is installed with the fonts (Geist and
Geist Mono share it).

## Phosphor Icons

Source: https://github.com/phosphor-icons/core

License text from the `@phosphor-icons/core` 2.1.1 npm package.

```text
MIT License

Copyright (c) 2023 Phosphor Icons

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
