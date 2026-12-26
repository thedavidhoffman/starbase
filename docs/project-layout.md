# Source organization

Projects are grouped by responsibility. Entry points, project files, assembly
metadata and licensing files remain at project roots.

| Project | Folders and responsibilities |
| --- | --- |
| Core | `Disc`: inspection, readers and models; `Menus`: extraction, assets and highlights; `Timeline`: authored timing; `Encoding`: policy and filter catalog; `Processes`: process ownership and cleanup |
| NativeHost | `Navigation`: engine, all engine partials and native bindings; `Playback`: pipelines, buffering, rendering and diagnostics; `Timeline`: measurements and checkpoints; `Extraction`: menu extraction; `Shaders`: shader assets |
| Plugin | `Pages` holds the Starbase landing page, `Assets` holds its graphics and the plugin image, and `Controllers` serves feature images. `Configuration` holds the Jellyfin plugin settings contract. |
| Plugin / Modules / DvdPlayer | Owns the DVD settings page, controllers, default library artwork, configuration, scanning, library storage, metadata, and playback sessions. |
| Inspect | Three source files remain at the root: CLI entry point, asset exporter and report writer |

Plugin namespaces follow their folders. Jellyfin calls the root `ServiceRegistrator`,
which delegates DVD registration to the module's `AddDvdPlayer()` method.
Disc-provider contracts live in the module's `Library` folder. Core retains
the shared `Starbase.Dvd` namespace. NativeHost retains
its existing type namespaces. Keep every partial class in one folder and namespace.

NativeHost and its checks compile selected Core sources directly. When moving a
shared file, update those project references. Native checks include NativeHost
sources recursively, excluding its entry point and generated build directories.

Both Windows and Linux packaging call `scripts/Stage-PlaybackRuntime.py` to stage
runtime dependencies and active shader assets from current inputs. Helper PDBs
are retained; source copies, build records/logs, and developer documentation are
excluded. Linux retains the self-contained runtime and diagnostic support.
`scripts/Check-Package.py` validates the release ZIPs. Follow the
[distribution contents policy](../README.md#build-and-package) for source access
at the release/repository level, separate from installed runtime files.
