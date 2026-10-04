# ScribeLite

ScribeLite is a local OCR app for Windows. The main app is a WinUI 3 desktop application that runs the Scribe.js OCR engine inside a hidden WebView2, so files and recognised text never leave the machine.

## Desktop app

Requirements:

- .NET 8 SDK
- Windows 10 or 11
- WebView2 runtime. It ships with Windows; reinstall it from Microsoft if it was removed.

Build:

```
dotnet build ScribeLite.WinUI\ScribeLite.WinUI.csproj -c Debug -p:Platform=x64
```

Run the built executable:

```
ScribeLite.WinUI\bin\x64\Debug\net8.0-windows10.0.19041.0\ScribeLite.exe
```

The Windows App SDK is bundled, so the app is self-contained. The `Microsoft.Web.WebView2` package is referenced with a floating version (`*`). After the first restore, pin the resolved version from `ScribeLite.WinUI\obj\project.assets.json` if you want reproducible builds.

## Features

- Fully local: the engine, models, and all language packs are inside the app folder
- Drag and drop images or PDFs anywhere in the window, browse with `Ctrl+O`, or paste with `Ctrl+V` (files or raw screenshots)
- Multi-file queue processed one file at a time, with thumbnails and a rendered first page for PDFs
- OCR through the vendored Scribe.js engine, including direct text extraction from text-native PDFs without OCR and layout-aware output
- Speed and Quality recognition modes
- Bundled languages: English, German, Spanish, Portuguese (including Brazilian), Chinese Simplified, Japanese, Czech, and Slovak, with no Windows language packs needed
- Per-file results with character, word, line, and page counts plus timing, copy, save as .txt, and show in folder
- Copy-all and save-all export of every finished result
- Cancel a batch (takes effect after the current file)
- Salmon theme, Mica backdrop, custom title bar, and a light, dark, or system appearance switcher
- Settings in `%LOCALAPPDATA%\ScribeLite\settings.json` and errors in `log.txt`

## Legacy web app

The original Node plus Scribe.js web version is still in the repo (`server.js`, `public/`). Start it with `node server.js` (or `npm start`, or `start.bat`) and open http://localhost:3000/. Set the `PORT` and `HOST` environment variables to change the bind address.

The server needs a Scribe.js checkout. Point `SCRIBE_DIR` at your copy, or place it in `public/scribe/` (or `vendor/scribe/`). `/api/health` reports whether it was found.

Bundled OCR languages live in `public/tessdata/` and come from the standard tessdata repository: English, German, Spanish, Portuguese (covers Brazilian), Chinese Simplified, Japanese, Czech, and Slovak. To add more, drop extra `*.traineddata` or `*.traineddata.gz` files from https://github.com/tesseract-ocr/tessdata into that folder; they are picked up automatically.

## License

The OCR engine is Scribe.js, which is licensed under AGPL-3.0 (see `ScribeLite.WinUI/ScribeEngine/vendor/LICENSE-scribe-agpl.txt`). Distributing this app means complying with AGPL-3.0, which in short means offering the source to anyone you give the app to. A proprietary Scribe license is available from the Scribe authors if AGPL does not work for you.

