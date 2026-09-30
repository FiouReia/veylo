# Background effects

Choose either AI processor, start the camera, and use the Background controls. All four AI entries (automatic DirectML and explicit CPU) share the selection. Changing a background preserves inference sessions and temporal model history. Original, Flip and Grayscale do not apply backgrounds.

Solid accepts `#RRGGBB`; Apply color selects Solid. Blur strength ranges from 1 to 20 and blurs the camera behind the person. Choose image accepts PNG/JPEG/BMP. Choose video accepts local MP4/MOV/MKV/WebM/AVI and loops silently. Cancelling the picker preserves the selection. Missing media uses the selected solid color; errors appear beside the controls. Selections are session-only.

Images are limited to 64 MiB and 16 megapixels, decoded off the UI thread and resized to a maximum 1920-pixel side. Image alpha is flattened against dark gray. Images fill the camera frame with a center crop. Video decoding uses a fixed 640×360 center crop at 15 FPS; non-16:9 camera modes crop that result again. This keeps decoder memory and throughput bounded but is not full-resolution video playback. Audio is neither decoded nor played. Blur uses a maximum 320-pixel working side and a separable box filter; foreground colors can bleed into the blurred backdrop near edges. Mask/inference resolution still limits hair and motion quality.

## Decoder setup and provenance

Run `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-FFmpeg.ps1`, then rebuild. Other backgrounds work without FFmpeg. The executable is copied from ignored `.local/ffmpeg` to the app's `FFmpeg` output folder with its license and build information. No PATH installation is needed.

The script pins Gyan's FFmpeg 9.0.2 essentials Windows archive, 114768076 bytes, SHA256 `60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba`. [FFmpeg's download page](https://ffmpeg.org/download.html) links this Windows build provider. The [pinned release](https://github.com/GyanD/codexffmpeg/releases/tag/9.0.2) supplies the archive. Only the three expected archive entries are extracted; archive paths are never used as destination paths.

This build enables GPL and version 3, including x264/x265. Its supplied [GPL-3.0 license](FFmpeg.LICENSE.txt) and [build/component manifest](FFmpeg.BUILD.txt) are retained. The supplied manifest identifies FFmpeg source commit `946fcce07b`. The executable and downloaded archive are not committed. Before distributing a binary bundle, provide the corresponding source and license materials required for this exact FFmpeg build and its components; a repository link alone is not a complete binary distribution package. RVM has its separate retained GPL license. Veylo does not claim these third-party components are permissively licensed.

## Ownership and failure handling

Each AI processor snapshots an immutable selection once per frame. Each owns reusable rendering arrays; it never borrows a decoder's pooled buffer. The decoder publishes into a locked capacity-one slot, disposing the previous frame. Composition copies a consistent frame under that lock and caches its resized background until the version or target dimensions change.

FFmpeg receives a structured argument list without a shell. Input formats and protocols are restricted to the local media workflow (`file,pipe`); audio, subtitles and data outputs are disabled. Input decoding is limited to 16 megapixels. One background task reads tightly packed BGRA frames; another drains stderr into a bounded 4 KiB tail. Reads have a 15-second timeout. Stop, model deselection, effect deselection and close cancel the reader, kill the owned process, await exit, and release stored frames. A decoder failure falls back to solid color on the next UI status tick without stopping the camera.

RVM interpolates premultiplied predicted foreground and continuous alpha separately, then blends over the full-resolution background. This preserves background detail and avoids color from fully transparent model pixels leaking into edges. PP-HumanSeg retains its existing temporal smoothing. Background changes do not restart capture or reset either model.

## Repeating validation

Run `dotnet test Veylo.sln -c Release --no-build --no-restore` after setup/build. The media integration test generates its own short local test pattern, verifies frames continue beyond the clip duration, tests corrupt input and disposes the decoder. To run without downloaded models or decoder, filter with `--filter "Category!=ModelIntegration&Category!=MediaIntegration"`.

For live validation, supply your own image and video to `scripts/Smoke-Test.ps1 -Capture -Backgrounds -ImageBackground <path> -VideoBackground <path> -DurationSeconds 5`. It selects all backgrounds with both automatic AI models, samples preview metrics, stops/restarts capture and closes the app. The files are opened only as backgrounds; camera frames are not saved. Local measurements and limitations are in [PERFORMANCE.md](PERFORMANCE.md).
