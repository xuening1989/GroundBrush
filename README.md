# GroundBrush

**English** · [简体中文](README.zh_CN.md)

GroundBrush turns PCD point clouds into PGM/YAML occupancy maps on Windows. Inspect a grid cell next to its original 3D returns, edit the road mask, and export a navigation map or a standalone RGB viewer. All processing runs locally.

[Download Windows x64](https://github.com/xuening1989/GroundBrush/releases/latest/download/GroundBrush-Windows-x64.zip) · [Latest release notes](https://github.com/xuening1989/GroundBrush/releases/latest) · [Build from source](#build-from-source) · [MIT license](LICENSE)

![GroundBrush showing a synthetic campus in the standalone RGB viewer](docs/preview.png)

*The example uses a synthetic point cloud. The download contains no site data.*

## Quick start

Extract the ZIP to a writable folder on Windows x64 and run **GroundBrush.exe**. You need .NET Framework 4.8 or later in the 4.x series. The app works offline without Python or ROS. Its controls are in Chinese. This guide includes their on-screen labels.

1. Put the original cloud `park_align.pcd` into `map/`. If you have a matching localization cloud, place `park_align_loc.pcd` beside it. Both clouds must use the same coordinate frame.
2. Click **PCD 制图** (Create map). Select the original PCD, check the scene, resolution and height range, and preview the grid.
3. Click **一键生成并优化** (Create and optimize) to save a single map in **output**. For stacked roads, use [layer export](#layer-export). For an interactive 3D page, check **同步生成三维展示 HTML** before single-map export.
4. Compare the grid with the cloud. To review scattered black cells on a road you know is clear, choose **框选残点** and drag a rectangle. Check the orange outlines before clicking **清理选中**. Press **Esc** to cancel the preview.
5. Check the route with **通行检查**. Save again at the top right only if you edited the map. Use the complete set of files from the same save.

For an existing map, choose **打开文件**. Review the mask before running **自动清地面** or **室内自动清理**. Expand **更多工具** for mask editing, smart brushes and detailed review.

| Folder | Contents |
| --- | --- |
| `map/` | Input clouds and initial maps. Additional cuts go to `map/初版/`. |
| `output/` | Optimized PGM, matching YAML, and the localization PCD when available. |
| `roi/` | Automatic and edited region masks for cleanup. |
| `html/` | Standalone 3D pages named after the original clouds. |
| `terrain/` | Color terrain PNGs with the same base name and pixel grid as the saved maps. |

## Map export

For the example above, `output/` contains `park_align_ground.pgm`, `park_align_ground.yaml` and, when paired, `park_align_ground.pcd`. The YAML points to the neighboring PGM. The PCD is an unchanged copy of the localization cloud.

Each optimized or edited map also produces `terrain/park_align_ground.png` beside the application. Click **地形** (Terrain) above the left pane to inspect it. Blue through yellow shows lower to higher surfaces within the scan. Orange highlights local height changes. Gray indicates sparse or irregular returns, and pale gray indicates missing returns. The PNG shows the measured terrain independently of brush edits. Use the paired PGM and YAML for navigation. Initial-only saves skip the PNG.

- **保存地图三件套** saves all three files. **另存为…** lets you choose a new location or base name. Repeated saves in the editor add the same suffix to the whole set. Explicit names must be unused. To update an existing batch, [rebuild it from the original cloud](#rebuild-a-map).
- Keep the PGM and YAML together. The initial grid origin is derived from the filtered points. Always use the metadata from the same cut. A slicing transform does not change the copied localization cloud.
- To continue manual editing, reopen the last exported PGM. The app can recover the source cloud using the recorded filename and the matching localization cloud in `map/` or one of its immediate subfolders.
- To work from an existing grid, open its PGM and YAML with the PCD used to produce it. For example, use `park_loc.pgm`, `park_loc.yaml`, `park_loc.pcd` and the original `park.pcd`. Use **地图信息** to check the selected files.

### Slicing options

**自动推荐** estimates the scene from the height distribution. **手持室内** and **手持室外** select the indoor and outdoor presets. **导入 YAML** imports a slicing preset. Map metadata and slicing presets have different formats.

| Preset | Resolution | Z range | Neighbor radius | Minimum neighbors |
| --- | --- | --- | --- | --- |
| Indoor | 0.02 m | 0.10 to 1.80 m | 0.5 m | 10 |
| Outdoor | 0.08 m | −6.5 to 6.5 m | 0.5 m | 10 |

For a street with several levels, keep **自动推荐** or use `--preset auto`. With zero pose and normal height selection, the app samples local low surfaces and expands the outdoor range when supported terrain extends beyond the preset. Explicit presets and imported slicing YAML keep their specified bounds. Recut the original PCD to recover returns omitted by an older slice. Use the new YAML because the map origin and dimensions may change.

Cleanup checks returns relative to the local surface. Repeated steps can identify separate landings while the stair flight remains blocked. The app checks floors under overhead structures and the upper edge of a measured drop. Inspect thresholds, unobserved gaps and stacked levels separately. A single 2D grid cannot describe two routes at different heights in the same cell.

Z is measured after the configured inverse pose transform. Distances use metres and rotations use radians. The automatic indoor preset may adjust for a floor offset when it detects both floor and ceiling. Check the preview on ramps, tall workshops and multi-level scans. Folder selection prefers an original cloud over its matching `_loc` and skips `_crop*` and `_loc2`. Select a file explicitly if the folder contains more than one site.

Open **更多参数与保存方式** for slicing parameters, YAML import and export, and additional save options. Choose **仅存初版** to save just the first PGM and YAML, or **生成并编辑** to inspect the initial map before cleanup. Both actions save a new initial map and leave existing batches intact. Collapsing the settings preserves edits.

### Browse saved maps

Click **查看已生成地图** on the home screen to preview the PGM and YAML pairs in `output/`. Recent batches appear first, with levels in ascending order. Select any entry to pan or zoom. Previewing does not load a point cloud or write files.

Click **打开所选层** or **打开编辑** to edit or check a route. Select the original mapping PCD if prompted. **返回选层** takes you back to the current layer in the list. Closing the preview or selecting the same map preserves edits and undo history. If you have unsaved edits, you can cancel a switch to another map and save first.

### Rebuild a map

Select the same cloud in **PCD 制图**, select a batch in the list, then click **重新制图**. Check the preview and click **一键生成并优化** or **分层导出**. If a matching batch exists, the dialog shows its name and the proposed copy name.

- **覆盖原有结果** (Replace) keeps the batch name and updates the initial maps, optimized maps and YAML in `output/`, road masks in `roi/` and terrain images in `terrain/`. Single maps also refresh the matching localization cloud copy when available. Replacing a layered batch updates every level, even when you selected L02. **This replaces manual edits to maps and masks in that batch.**
- **另存一份** (Save a copy) keeps the original batch and uses one available number for all files, such as `park_align_2_L01_ground.pgm` and `park_align_2_L02_ground.pgm`.
- **取消** (Cancel, the default) returns to the preview without writing files.

Save any pending edits first. If the level count, files or source cannot be matched, save a copy. The app prepares all results before replacing files and attempts to restore the old batch if a replacement fails. The input PCD stays intact. Command-line `--layers` still creates a new batch.

### Layer export

Open **PCD 制图** and select the original cloud. If saved maps match, the app previews them first. Click **重新制图** to rebuild. Keep **自动推荐**, leave HTML unchecked and close the advanced controls. If the preview identifies multiple surfaces, click **检测到 … 层 · 分层导出**. You can also request a check with **识别并分层导出**. Use the list or **切换预览** to compare levels and **打开所选层** to edit one or check a route.

Layer export checks horizontal, vertical and diagonal profiles across stair flights. The landings can appear separately while the steps remain blocked. Upgrading the app leaves existing maps unchanged.

The program groups continuous surface patches by elevation, follows the measured local ground and processes each group separately using the outdoor template with automatic height bounds. Keep the template pose at zero and height inversion off. Layers share the source coordinate frame and grid lines. Each has its own bounds and YAML origin. Use each PGM with its own YAML. Layer export keeps unobserved space and areas outside the detected road mask unknown where the grid would otherwise be free.

Levels are numbered from low to high. For example, `output/park_align_L01_ground.pgm` and `.yaml` form one pair. Keep `roi/park_align_L01_ground.roi.pgm` to reuse the road area identified before cleanup. Regenerating it from a cleaned grid may narrow the area. Initial maps go in `map/初版/` and terrain images in `terrain/`. Provide a separately verified localization cloud for each level. Layer export does not attach an entire site's localization cloud to individual levels.

Small or fully overlapping decks, ceilings, disconnected surfaces and ramps with similar height ranges may be ambiguous. If fewer than two distinct groups are found, layer export stops. Review each level in 3D and check stairs, edges and overhead clearance before use. Cross-level routing and map switching are outside the static passage check.

For unattended export, run `GroundBrush.exe --layers "map\park_align.pcd"` from the application directory. A folder containing one cloud group is also accepted.

## Standalone 3D viewer

Click **生成三维展示** and select an original `*_align.pcd` or `*_origin.pcd` with an `rgb` or `rgba` field. Both names also work for export during map creation. For example, `park_origin.pcd` produces `html/park_origin.html` and pairs with `park_origin_loc.pcd` when available. You can also export a page without creating a map. The viewer loads the original coordinates and colors in blocks, draws fewer points during movement, then restores full detail. Indoor views hide the ceiling initially. Choose **全高度** to show all heights.

Open the HTML in a recent Edge or Chrome browser. Rotate, pan, zoom, adjust point size or height limits, change color modes, measure distances, or export a PNG. Measurements are approximate. Regenerating a page updates the app-generated file with that base name, so use distinct names for different sites.

A matching colored localization cloud can be viewed as a second layer. During map creation, the page uses the newly saved map. A separate export checks the standard `*_ground` set and requires matching source metadata and localization data. The viewer omits grid overlays for transformed maps, nonzero yaw or sides longer than 16,384 cells.

For embedding, host the file where scripts and iframes are allowed. Click **嵌入**, enter the HTTPS address and copy the generated code. A relative filename also works if both pages share a directory. **The HTML contains readable point cloud data and any included map layers.** Check the sharing scope before distributing it.

## Review and editing

### Review scattered cells

After automatic cleanup, press **9** or select **框选残点**. Drag across a verified section of road. The preview looks for measured single cells and pairs surrounded by free space, including gaps in the road mask. It checks neighbors beyond the rectangle so a wall crossing the boundary stays out of the selection. Unknown cells and larger connected obstacles are skipped. Check for low objects and hanging obstacles before confirming.

Redraw to change the selection or press **Esc** to cancel. **清理选中** applies the highlighted cells as one edit. **Ctrl+Z** undoes the batch and **Ctrl+Y** redoes it. The preview alone does not change the map or its mask.

Indoors and outdoors, **强制擦除** (Force erase) and **恢复原图** (Restore) work across the entire grid, including excluded areas. Force erase can mark real obstacles and unknown cells free. Reduce the brush to **单格** to work one cell at a time. Restore uses the pixels from the map you opened. Save the map to keep pixel edits. **保存范围** saves only the mask.

### Indoor floors

To include low objects omitted by an older 0.80 m slice, regenerate the map from the original PCD and use its matching YAML. When upgrading just the EXE, check the indoor YAML in `config/`. A local template takes precedence over the built-in preset.

On sparse ramps, automatic cleanup checks the local floor height and looks for measured floor points in all four quadrants. It keeps uncertain cells near drops and dense obstacles. Check low objects and platform edges in the 3D view. Use **残留检查**, **上一处** and **下一处** to review groups. Only use **清理本组** after verifying that the whole group is clear.

The indoor mask limits automatic cleanup. Manual tools can reach outside it. Smart tools still require evidence.

### Outdoor roads and masks

Open **更多工具 → 道路范围** to review the mask. Use **补选道路** to include road surface and **排除区域** to exclude non-road areas. Green marks the selected area, dark green indicates removable ground, blue marks elevated projections and red marks retained cells. Outdoor automatic cleanup and smart tools stay within the mask. Expanding the mask does not automatically erase its contents. Manual pixel edits do not expand the road mask used by the passage checker.

**自动清地面** removes supported ground returns. **仅清高处投影** targets high projections with observed ground below, more than 3 m of separation and no intermediate obstacle evidence. A high return by itself is insufficient. Inspect curbs, steps, thin poles, parking areas, vegetation and unobserved patches in the original cloud.

When processing a single dense outdoor cloud, GroundBrush rechecks sunlit and blue-green paving that may resemble vegetation. It also checks side roads on the same continuous ground surface. Painted areas need repeated ground returns in each cell and support from surrounding cells.

Several passes along one road can leave overlapping height layers in the same PCD. On light gray paving with RGB data, automatic cleanup checks whether the layers gradually merge into the surrounding road. Repeated samples in one cell alone cannot establish continuity. Check steps, curbs, overhangs and unresolved layers in 3D before using **通行检查**. Cleanup leaves the PCD and its registration unchanged. To regenerate the road area on an older map, use **恢复自动** after saving any manual edits you want to keep.

The outdoor refinement checks local surface continuity before testing whether isolated low returns at road edges affect connectivity. The automatic connectivity check uses the built-in vehicle profile. A changed automatic result refreshes its saved mask. Hand-edited masks and explicit imports take priority. Use **恢复自动** to restore the calculated mask and **保存范围** to save it. Mask files are separate from the edited PGM. Keep their header comments when copying them.

## Passage checks

Press **F8** or click **通行检查**. The read-only window can preview automatic cleanup or examine the current edited grid. Select two points on the map or enter map coordinates. A blue curve is a candidate route. A red straight segment is blocked. Orange indicates limited clearance.

The check uses the centres of the selected cells. The panel shows the evaluated coordinates and final approach angle, measured counterclockwise from map +X. The checker can straighten the approach through a narrow opening and turn earlier near the destination. If a collision-free curve within the lateral limit lacks clearance, the checker first adjusts the curve locally. If clearance is still insufficient, it uses the same search path to try lining up earlier with the tightest opening. The endpoints stay fixed. The checker resamples the full curve and keeps the original result unless the new curve passes the road mask, swept-footprint, turning, offset and clearance checks. Review both the lateral offset and the separate 10 cm clearance result. A failed search does not prove the entire corridor is blocked.

With **限道路范围** enabled on an automatic indoor mask, a failed two-point search can show a read-only comparison. The checker keeps the same endpoints, vehicle, obstacles and lateral limit while checking the grid without the mask. Markers identify sampled vehicle centres outside the mask. Click a marker to see its coordinates and the lowest return relative to the estimated floor. **回编辑器定位** opens that location in the editor. The scoped check still fails even if the comparison meets the clearance target. Verify the floor and overhead clearance on site. Edited and imported masks skip the comparison.

Under **车身参数**, check the front and rear distances from the reference point, width, padding, inflation radius, cost factor, lateral offset and minimum turning radius. The window shows the active dimensions. Changes apply to this check only. Reset restores the embedded defaults. Inflation costs and physical clearance are evaluated separately.

**Check the profile against your equipment.** A white cell may be unobserved. The estimated road area can include non-road surfaces. Static route checks do not account for live obstacles, controller tracking errors or braking. Verify actual clearances independently. GroundBrush does not start ROS or command a vehicle.

## Controls and file formats

| Action | Control |
| --- | --- |
| Zoom, pan, reset | Wheel, right-drag, Home |
| Brush diameter | Ctrl + wheel |
| Switch between mask and map | R |
| Edit tools, include and exclude | 1–6, 7 and 8 |
| Preview scattered cells | 9 |
| Cancel preview and pan | Esc |
| Undo and redo | Ctrl + Z, Ctrl + Y |
| Save current mask or map, save map as | Ctrl + S, Ctrl + Shift + S |

The reader supports ASCII, binary and binary_compressed PCD with floating-point XYZ, 8-bit P2/P5 PGM and trinary YAML with a single-line origin. Each map can contain up to 40 million cells.

The reader processes binary data in blocks and checks memory for the point arrays. It preserves the full point count when loading a cloud. XYZ and RGB alone take about 1.49 GiB per 100 million points. Filtering, cleanup, HTML export and the browser need additional memory. The practical limit depends on available memory and .NET array sizes. Each length field in `binary_compressed` is limited to 4 GiB minus one byte. For larger payloads, export the original data as `binary` or split it by area. If only the grid exceeds the cell limit, increase the cell size or split the area.

## Command line

Run PowerShell 7 from the extracted folder. Each example shows a separate operation. Choose unused PGM names for batch jobs.

```powershell
# Export the RGB viewer from the original cloud
$p = Start-Process -WindowStyle Hidden -Wait -PassThru -FilePath .\GroundBrush.exe -ArgumentList @('--html','map\park_align.pcd')
$p.ExitCode

# Create, optimize and export a viewer
$p = Start-Process -WindowStyle Hidden -Wait -PassThru -FilePath .\GroundBrush.exe -ArgumentList @('--slice','park_align.pgm','map\park_align.pcd','--preset','auto','--optimize','park_align_ground.pgm','--html')
$p.ExitCode

# Optimize an existing, unambiguous map folder
$p = Start-Process -WindowStyle Hidden -Wait -PassThru -FilePath .\GroundBrush.exe -ArgumentList @('--auto','park_result.pgm','map')
$p.ExitCode
```

Use `auto`, `indoor`, `outdoor` or a slicing YAML path for `--preset`. Omit both `--optimize` and `--html` to save only the initial cut. With `--auto`, use `--only-high` or `--no-high` to select elevated projection handling. `--single` disables the auxiliary dense cloud during cleanup. It does not disable the export of a paired localization cloud.

Exit code 0 indicates success, 2 an error and 3 an error writing the diagnostic log. For slicing or viewer errors, check the system temporary directory for `GroundBrush-slice.error-*.txt` or `GroundBrush-html.error-*.txt`. A viewer failure after a successful map save leaves the map intact.

## Build from source

Use Windows x64, PowerShell 7.3 or later, Visual Studio 2022 Build Tools with .NET desktop build tools and the .NET Framework 4.8 developer tools. Run these commands from the repository root.

```powershell
.\build.ps1
.\build.ps1 -Test
.\build.ps1 -Test -Package
```

The first command builds the application. The second runs synthetic tests in a temporary folder. The third tests and writes `dist\GroundBrush-Windows-x64.zip`. The window tests require a Windows desktop session. The package contains the program, two slicing templates, documentation, the synthetic preview and the license. Its data directories are empty.

To change the app version, edit only `AssemblyVersion` in `src/Program.cs`. The interface shows the first three components. Keep the generated ZIP filename when publishing a release so the download link stays valid.

The C# sources live in `src/` and the embedded viewer in `src/viewer/`. The compiler embeds the defaults in `config/vehicle.yaml`. The sample uses a 0.70 m × 0.54 m body with 0.03 m padding per side. Rebuild to change the defaults for both passage checks and road-edge connectivity. The two slicing presets can also be edited beside the executable.

[Report an issue](https://github.com/xuening1989/GroundBrush/issues) · [MIT license](LICENSE)
