# 18. Previews and Media Processing

Previews and media playback are derived views of stored file content. Failure to generate or transcode a derived representation never changes the validity of the original file.

## Preview generation

The recurring preview job selects eligible manifests that do not have a current preview result. It skips empty files and active uploads, opens the file through the normal storage pipeline, chooses a generator by content type, and stores the resulting WebP bytes as content-addressed data. A maintenance job clears previously stored preview data for the empty-content manifest using its indexed content hash.

Image, document, vector, sticker, 3D, audio and video preview generators use managed .NET libraries. Mediana also reads audio and video metadata.

| Source | Processing path |
| --- | --- |
| Raster images | ImageSharp decoding, resizing, and WebP encoding. |
| HEIC/HEIF | Mediana.Images.Heif decoding, then ImageSharp. |
| Camera RAW | Mediana.Images.Metadata selects and decodes an embedded JPEG. ImageSharp resizes and encodes the result as WebP. |
| PDF | Mediana.Documents.Pdf renders the first page, then ImageSharp encodes it. |
| Word (`.docx`) | Mediana.Documents.Word lays out the document and renders the first page directly, then ImageSharp encodes it. |
| PowerPoint (`.pptx`) | Mediana.Documents.Presentation renders the first slide directly, then ImageSharp encodes it. |
| Excel (`.xls`, `.xlsx`) | Mediana.Documents.Xls/Xlsx reads cells; Mediana.Drawing draws a worksheet grid; ImageSharp resizes and encodes it. |
| SVG/SVGZ | Mediana.Images.Svg renders to pixels, then ImageSharp encodes them. |
| Telegram TGS | Mediana.Images.Tgs renders a static poster, then ImageSharp encodes it. |
| STL, OBJ, 3MF | Mediana.Models.Mesh renders geometry on the CPU; 3MF can use an embedded thumbnail. |
| Plain text | Mediana.Drawing draws text with its bundled fonts; ImageSharp encodes it. |
| Audio and video | Mediana reads artwork, extracts video frames and decodes audio for waveforms. ImageSharp encodes preview images as WebP. |

PDF previews render the first page with managed Mediana.Documents.Pdf and encode it through ImageSharp. PowerPoint previews render the selected first slide directly through Mediana.Documents.Presentation; other slides are not rendered, and no intermediate PDF is produced. Word previews render directly through Mediana.Documents.Word. Invalid input and features explicitly rejected by the readers fail preview generation. PDF text extraction uses Mediana.Documents.Pdf; neither path requires PDFium or Docnet.

Office thumbnails are derived summaries, not a full Office layout engine. Word and PowerPoint use Mediana font substitution and embedded font resources; Cotton supplies no custom font resolvers. Word documents without a page size use A4; section page sizes and fractional measurements are preserved. PowerPoint reads the selected slide and its referenced layout, master, theme and images. PowerPoint rendering rejects required characters that its font resources cannot resolve. Spreadsheet thumbnails show up to six columns and fourteen rows from the first worksheet, preserving missing row and column coordinates; they do not reproduce workbook formatting, charts, or pagination.

PowerPoint previews read the compressed package from a seekable stream and load the parts needed for the first slide. The compressed input and total uncompressed package are each limited to 256 MiB, with a 32 MiB limit per part. The renderer uses a 128 MiB buffer budget and a limit of 16,777,216 pixels per decoded image or samples per raster surface.

For JPEG images embedded in PowerPoint slides, JFIF chroma positioning takes precedence when JFIF and EXIF disagree. Other image validation remains enabled.

Text, worksheet grids and audio waveforms use Mediana.Drawing antialiasing. Text renders directly at the requested size; worksheet grids use a 640 × 480 canvas and are only reduced for smaller previews. Text and worksheet glyphs are resolved by Mediana using its bundled fonts, without scanning installed fonts. ImageSharp.Drawing, SixLabors.Fonts, EasyExtensions.Drawing and EasyExtensions.Fonts are no longer required.

Searchable text from PDF, DOCX, PPTX and XLSX is extracted with Mediana without rendering or loading fonts. DOCX extraction includes headers and footers; PPTX extraction follows the declared slide order and includes speaker notes; XLSX extraction includes worksheet names and cached cell values. PPTX text is read from package parts without loading embedded media, and does not require slide dimensions. Invalid or unsupported document content is recorded as a file indexing error without stopping other documents in the batch.

Word previews render supported emoji with the embedded Microsoft Fluent Flat artwork through Mediana.Drawing.Emoji.Fluent. Rendering uses no installed emoji font or network access. Font substitution and missing-character rendering follow Mediana’s built-in policy.

SVG and SVGZ previews use managed Mediana.Images.Svg. TGS posters use Mediana.Images.Tgs, omit Puppet deformation effects and use stored property values without evaluating expressions. Both encode WebP through ImageSharp, keep a transparent background and reject other unsupported features instead of rendering partial content. SVG input and expanded SVGZ are limited to 16 MiB; both vector renderers have a 20-second cancellation timeout. Neither path requires SkiaSharp, Skottie or HarfBuzzSharp.

Camera RAW previews find embedded JPEG images in CR2, CR3, NEF, NRW, ARW, DNG, RAF, ORF, RW2, PEF, and SRW files. The small preview uses the smallest embedded image with enough pixels; the large preview uses the largest. The source file's orientation is applied before encoding both results as WebP. The RAW sensor data is not developed; files without a usable embedded JPEG cannot produce a preview. Source size, JPEG candidates, and decoded pixel count are bounded.

Files named as HEIC or HEIF are checked for JPEG, PNG, GIF, BMP, WebP and TIFF signatures in memory. A matching signature uses the ordinary image generator; other inputs use the HEIF decoder.

Video previews use embedded cover art when available. Otherwise, clips up to one second use the first frame; longer clips use a frame from the middle.

Telegram `.tgs` stickers are gzip-compressed Lottie animations. The preview generator renders a frame from the middle of the animation as a static WebP poster. Expressions are never executed; properties use their stored values and keyframes. It limits the expanded JSON to 8 MiB. A public file-share page displays the poster when it exists; animated playback is not provided.

Preview metadata is written only after the derived object exists. Each successful result records the generator’s stable identifier and version. To check the current values, see `Id` and `Version` in the corresponding [preview generator](../../src/Cotton.Previews/). For [mesh previews](../../src/Cotton.Previews/MeshPreviewGenerator.cs), check the version for the specific model extension. Only changes to that generator's version make the result eligible for automatic regeneration. Existing cached previews without a recorded generator remain available and are excluded from version-based regeneration; their generator is not inferred from current filenames.

Failed attempts use a fingerprint of the registered generators to retry after the available processing capabilities change. A failed refresh preserves the previous cached image and does not retry on every job run. Re-running generation is idempotent because identical output has the same storage hash.

## Failure classification

An unsupported or corrupt individual file records a preview-generation failure and the job continues. Process cancellation, storage unavailability, and unexpected infrastructure errors remain real failures and are logged accordingly.

Metadata extraction distinguishes unsupported media and timeouts from request cancellation and storage errors.

The RAW preview generator passes the source stream directly to Mediana with a 512 MiB input limit. The separate asynchronous image metadata reader copies its input to a temporary file that is deleted when the stream closes.

## Content metadata

Extracted content metadata is stored in `file_manifests.metadata` as a flat string dictionary. New extractions set `metadataExtractorVersion` to `"3"`. The extraction job runs every 15 minutes and processes up to 500 eligible manifests. Both the job and the extraction endpoint skip version 3. They reprocess version 2 for MP4 and WAV, AVI and Matroska/WebM video missing frame dimensions, and media with a recorded extraction error. Other versions and manifests without a version remain eligible.

Legacy processed flags and image dimensions do not prevent reprocessing. Reprocessing replaces the extractor-owned `contentMetadata.*`, `image.*`, and `media.*` keys while retaining custom metadata outside those namespaces. This also removes oversized fields from earlier extraction versions as files are processed.

Image extraction retains a selected set of useful fields: dimensions, format, camera and lens make/model, orientation, capture dates, exposure, aperture, ISO, exposure bias, flash, focal length, white balance, and GPS coordinates/altitude. HEIC, HEIF, AVIF and supported camera RAW files use the same extraction pipeline. Keys preserve the existing directory/tag shape, for example `image.Exif IFD0.0.tags.Make.271`; duplicate tags from repeated directories are stored once. GPS also includes decimal `image.GPS.0.latitude` and `image.GPS.0.longitude` values. XMP packets, ICC profiles, manufacturer data blocks, embedded thumbnails, copyright tags, and parser diagnostics are excluded.

Selected tag values preserve numeric precision and rational numerators and denominators. Text values longer than 1,024 characters are omitted. Strings containing a zero byte use JSON string escaping with `.encoding = "json"`, because PostgreSQL text cannot store zero bytes. Periods and tildes within source key segments are escaped as `~1` and `~0` respectively; zero bytes use `~2`. Image input is copied asynchronously to a temporary file that is deleted when extraction ends; the synchronous metadata parser reads that local copy. If formatting a selected tag's description fails, its value and the other tags remain available and the failure is logged.

Audio and video extraction retains available fields from Mediana container and stream metadata: duration, container and codecs, dimensions, frame rate, rotation, pixel/color information, audio sample rate/channels, bitrate, language, dates, location, and selected title/artist/album/track/disc/genre tags. Examples include `media.format.tags.location`, `media.streams.0.codec_name` and `media.streams.1.tags.language`. Programs, chapters, arbitrary tags, and unrelated side data are excluded. The summary keys used by audio playback remain available. Selected metadata tags are bounded to 4 MiB in total; exceeding the limit fails extraction rather than storing a truncated result. Unavailable probes and infrastructure errors do not record the current extraction version.

Supported metadata depends on the source format and the reader's understanding of it. Extraction keeps the selected fields that are present; it does not preserve the complete source metadata tree.

## Serving previews

Preview URLs use encrypted references to immutable content hashes. The preview endpoint verifies the owning row and storage reference before opening the blob.

Serving is bounded by a process-wide semaphore. Requests wait for available capacity instead of receiving `429` during normal user activity. This protects storage and decryption throughput while preserving the expectation that a valid preview eventually loads.

Immutable preview responses use strong validators and long-lived caching. A matching entity tag returns `304`; a cache miss streams the stored WebP object through the normal decryption and decompression pipeline.

Preview and avatar hashes are durable liveness references for garbage collection.

## Seekable media source

Mediana reads container metadata and media packets directly from the seekable concatenated stream backed by encrypted storage. The stream is seekable when the manifest supplies the total size and individual chunk lengths.

## HLS playback

Files natively supported by the browser are streamed directly. For other eligible videos, Cotton serves HLS on demand.

1. Resolve the download token and source file using the same public-share protection as direct download.
2. Verify token, file graph, node state, and media eligibility.
3. Open the seekable storage stream with Mediana.Auto under the probe concurrency limit.
4. Offer Original when Mediana can copy the video into MPEG-TS. Audio is handled independently, so an incompatible soundtrack can be converted to AAC without re-encoding the picture.
5. When video encoding is required, offer the browser-compatible quality profiles. They share a segment schedule and use separate encoder settings. Mediana writes each requested segment under the transcode concurrency limit.
6. Cache the media playlist without request credentials, as well as completed segments and detached sessions. Cotton closes the storage stream after each operation and fills each playlist with URLs for the current request.

HLS does not require a longer or separate secret. It uses the same download-token authority as the file it represents. Compact-token lookup protection applies before resolution on playlist, probe, and segment routes.

Segments are generated lazily and are not persisted as durable storage objects. Restarting the process clears probe and segment caches but does not affect the source file.

## Performance and isolation

- Preview serving, probing, and transcoding have independent concurrency limits.
- Background generation yields to active uploads and works in bounded batches.
- HEIC and other stream copies use asynchronous I/O.
- S3-backed hashing and media reads do not synchronously block worker threads.
- One failed item does not stop unrelated preview work.
- Each HLS session has a 256 MiB media buffer budget. Each MPEG-TS segment is limited to 64 MiB. The shared cache defaults to 512 MiB.

## Related sections

See [Storage Pipeline and Backends](06-storage-pipeline.md), [Upload and File Lifecycle](09-upload-file-lifecycle.md), [Garbage Collection](10-garbage-collection.md), and [Background Jobs](15-background-jobs.md).
