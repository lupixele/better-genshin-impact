# Small map hierarchical SIFT and regional classification positioning design

> Status: Version 1, the main program has been implemented, resources are only in the local Debug directory, pending NuGet package update and in-game acceptance · 2026-12-16 · Association: [Mask Window](mask-window.md)

## 1. Goal

1. Regenerate layered SIFT with 7.2 footage.
2. SIFT positioning supports layered scenarios and no longer only supports the surface.
3. When there is no previous point, first use YOLO classification to get the top5 areas, and then match them one by one, and return when the position is matched.
4. The minimap mask is compatible with the above changes.

The model is still iterating, first access the current `7.2-r3-merged` (category 212). In the future, when changing models, only the resource files will be replaced and the code will not be changed.

Not within the scope of this article: template matching algorithm, large map matching, mask support for maps other than Teyvat.

## 2. Current situation

| Location | Current Situation | Problem |
| --- | --- | --- |
| `SceneBaseMap.GetMiniMapPosition(Mat)` | FLANN matching for all features in each layer | There are 730,000 features on the surface of Teyvat, and each time takes several seconds |
| `SceneBaseMap.GetMiniMapPosition(Mat, prevX, prevY)` | Match the 3×3 blocks around the previous point | Teyvat only has surface features and cannot be matched after entering the layer |
| `Feature2DExtensions.KnnMatch` | If the matching points are ≥ 7 and the homography matrix can be calculated, it will be returned | If the interior points and scaling are not checked, the wrong coordinates will be returned |
| `NavigationInstance.GetPositionStable` | SIFT's `LayerScale` fixedly returns null | The mask is displayed according to 1 times the field of view, and the range in urban areas and layers is wrong |
| `BaseMapLayer.LoadLayers` | Read-only map features in the map directory | Do not recognize `layers_sift` directory |

`bettergi-ops` Resources already in the warehouse:

- Generator: `map-tools/BetterGenshinImpact.MapLayerSiftGenerator`.
- Models and mapping: `map_classify_sim.onnx` and `routes.json` under `map-classifier/转换/20261216_172320`.

## 3. Feasibility verification

2026-12-16 Verified with Python and OpenCV on winhost, limited to 4 threads. There was training running at that time, which took a long time and was only used to compare magnitudes.

| Verification item | Result |
| --- | --- |
| Global FLANN matching | ~5.7 s |
| Single surface classification | 0.2~1.2 s, 10,000~130,000 features |
|Single layered clip |Average ~4 ms |
| Model inference (CPU) | 6～26 ms |
| The model class name is consistent with `classes` of `routes.json` | 212 items |
| Desert screenshot | Ranked 1st in correct classification, 119-121 interior points, coordinates consistent with global matching |
| Screenshot of Xinjijie City | Correct classification `layer_Teyvat_g29` Ranked 2nd, there are 205 interior points in -1 layer, coordinates (24356.4, 4729.9); the single true value is about (24356.2, 4730.1) |
| Wrong candidate | Two screenshots matched 266 fragments without true values ​​for a total of 532 times, with 97 matching points ≥ 7 and up to 8 interior points |

The table above uses the `20261216_153057` model. After changing to `20261216_172320` and using the official resources output by the generator, retest: the correct classification of the desert is still ranked first, with 121 interior points; the correct classification of Xinjijie City has risen to first, with 206 interior points in the -1 layer. Both coordinates are consistent with the above table.

Limitations of verification:

- There are only two real mini-maps, the desert and Xinjije City.
- Model accuracy is derived from synthetic data. The hit rate of the top5 samples strictly reserved in the test set is about 94%, and there are no real machine statistics.

## 4. Resources

### 4.1 Hierarchical SIFT

The old product was 313 copies generated in August, and the current model's routing requires 334 copies. The missing 21 copies are all in Teyvat. 2026-12-16 All have been regenerated, and the number is consistent with the route.

| Map | Old Products | Required |
| --- | ---: | ---: |
| Teyvat | 266 | 287 |
| MoonCanon | 17 | 17 |
| TempleOfSpace | 16 | 16 |
| SeaOfBygoneEras | 11 | 11 |
| AncientSacredMountain | 3 | 3 |

The layered rock giant abyss and the Abyss Palace are not layered.

- The Teyvat base map uses `拼图结果\7.2\map_2048.png`, and other maps use `拼图结果\Last`.
- The generator looks for basemaps by filename prefix and requires only one candidate per map. The `7.2` directory does not meet the requirements. You need to prepare the input directory separately and put in files such as `Teyvat_2048.png`.
- Fully regenerated, output directly to the local Debug directory, without overwriting old export products.

### 4.2 Surface partition grid

The surface class of `routes.json` only has an area ID and no boundaries. Derived from `map-classifier/export_surface_grid.py` of `bettergi-ops`:

1. Read the first-level area polygon of `scene3_worldArea.json` and convert it into base map coordinates.
2. Each category takes the union of member areas and extends it to 256 reference units.
3. The 1024 px grid number covered by the output is consistent with the existing 38 rows × 44 columns feature block of the main program.
4. Write the map size and grid size for verification by the main program. The result is placed in the `surfaceGrid` field of the routes file, and the original fields remain unchanged.

In the trial calculation, the grids of 18 surface classes covered 730,092 / 730,553 features.

### 4.3 Storage location

The development stage is placed directly under `BetterGenshinImpact/bin/x64/Debug/net10.0-windows10.0.22621.0/`. The relative path is the same as the following table. The NuGet package will not be updated yet. Provided as a NuGet package at the time of release and requires manual updating.

| Package | Contents |
| --- | --- |
| `BetterGI.Assets.Map` | `Assets/Map/<MapType>/layers_sift/`, including `layers_sift.json`, `.kp.bin`, `.mat.png` |
| `BetterGI.Assets.Model` | `Assets/Model/Map/minimap_classify.onnx`, `Assets/Model/Map/minimap_routes.json` (including surface grid) |

Model and routes files must be published as a pair. Hierarchical features are looked up by `groupId + floor` and merging or splitting categories does not require SIFT regeneration.

## 5. Main program design

### 5.1 Division of responsibilities

| Class | Responsibilities |
| --- | --- |
| `MiniMapRegionClassifier` (new) | Input the color minimap and the current `MapTypes`, and output the candidate partitions sorted by probability. Fixed use of CPU, no understanding of SIFT |
| `MiniMapSiftLocator` (New) | Determine the search order of basemaps and layers, and verify matching results. Do not save location status |
| `BaseMapLayer` (Extended) | The layer type shared by the whole layer and grouped layering, including name, layer ID, group ID, floor, crop range and highlight range. Use `IsGroupLayer` to distinguish, grouped and hierarchical features are loaded on demand |
| `GroupLayerManifest` (new) | `layers_sift.json` data structure, named and not bound to SIFT |
| `Feature2DExtensions` (Extended) | Removed query feature extraction and added a matching method with geometric check. Existing `KnnMatch` reserved for big map |
| `SceneBaseMap` (modification) | Hold the locator, the entire layer `Layers` is stored separately from the group layer `GroupLayers`, `LocateMiniMap` returns `MiniMapMatchResult` |
| `MiniMapMatchResult` (Extended) | Add the ID, group ID, name, and floor of the map and hit layer. Common to SIFT and template matching |
| `NavigationInstance`(modification) | Save the last matching result. Discard when changing maps, record logs when entering and exiting layers or switching floors |

The abstraction of the layer follows the `feat/group-layer-v1` branch, and the field meaning is consistent with the `BaseMapLayerByTemplateMatch` matched by the template. The search order and verification are not inherited: this branch is sorted by floor difference and returned on the first hit, and floors in the same group share the background, so the first hit may not be correct.

The floor status is placed in `NavigationInstance`. The map instance is a shared singleton, masking and pathfinding are used at the same time, and their respective states cannot be saved in it.

### 5.2 Hierarchical feature loading

- Read-only list at startup, and load features when a layer is used for the first time. The descriptor is stored as an 8-bit integer. There are 334 copies of a total of 555,000 features. The entire load is less than 100 MB, so it is retained after loading, and the number is not limited.
- Feature points are coordinates in the cropped image. When loading, add `cropX` and `cropY` to convert them into coordinates of the entire image.
- Maps with `layers_sift` only load layer 0 whole map features and no longer load the old -1 and -2 layer files.

### 5.3 There is a previous point

Match in the following order and return after verification:

1. The last floor hit.
2. Other floors in the same group.
3. 3×3 neighborhood block of the surface.
4. The points are expanded to other grouping layers within 100 game units outside the highlighted range, and the layer with the most internal points is selected. The cropping range has a larger error-tolerant margin, and using it to filter will yield about half more candidates.

`SetPrevPosition` Only coordinates are provided, and the map and layer it belongs to are treated as unknown.

### 5.4 There is no previous point

The entrance is `SceneBaseMap.GetMiniMapPosition(Mat)`. Pathfinding, recording, scripting interfaces, and masks all pass through here.

1. Fill the minimap circle with black, use `INTER_AREA` to zoom to 128×128, convert to RGB and then classify.
2. Filter the category according to the current map, and then take the top 5 to avoid the quota being occupied by other maps.
3. Extract SIFT features once from the original resolution minimap for reuse by all candidates.
4. Match by category from high to low probability. The merged class expands all members.
   - Surface class: Merge the features of the corresponding grid and then match.
   - Independent basemap class: Match the basemap characteristics of the map.
   - Hierarchical class: matching layer by layer, matching points of each layer are not mixed. Take the floor with the most interior points in the same category.
5. A certain class will be returned immediately after passing the verification and will no longer match subsequent classes.
6. If all fails, handle according to 5.6.

There is only one base map category for Strata Rock Abyss and Abyss Palace, so they can skip the classification and match directly.

Floors in the same group share the same background and may all pass the verification. At this time, the coordinates and scaling are still correct. The floor is only used as a search prompt for the next frame and is not guaranteed to be accurate.

### 5.5 Geometry Check

The match is successful only if all are satisfied. The following are the initial values, which need to be calibrated with more real machine screenshots:

| Condition | Initial value |
| --- | --- |
| Number of points within RANSAC | There is no previous point ≥ 12, there is a previous point ≥ 8 |
| Horizontal and vertical scaling difference | ≤ 10% |
| Rotation | Offset ≤ 10%, the minimap always faces north |
| Field of view magnification | 1 to 3 times, leaving 10% margin at both ends |
| Mini map center | Falling within the candidate search range |

When there is a previous point, the search range is small and there are few false matches. Among the 880 fields of view simulated by the base map, 10 have 8 to 11 interior points and pass other checks, 9 have an error within 12 px, and one is off by 16 px. Requiring 12 inliers would fail localization in this part of the low-texture scene.

Floors with few features may not reach 12 inliers and should be checked individually during calibration.

### 5.6 Handling when all failures occur

| caller | processing |
| --- | --- |
| Pathfinding, recording, scripting | Then match the entire base map, if it still fails, match the layers that have not been tried yet, and also undergo geometric verification |
| Mini map mask | Do not run full map matching, hide the points, wait for the next frame to try again |

The mask continues to receive new frames. If you run full-graph matching every time it fails, it will occupy the CPU for a long time.

### 5.7 Resource exception

- Missing model or routes files, inconsistent class name order, inconsistent map size: record a warning, deactivate classification, and all callers will directly match the entire map, including masks.
- Features of a certain layer are missing: a warning is logged and the layer is skipped.

## 6. Minimap mask

`MapMaskTrigger` has passed the `NavigationInstance.GetPositionStable` positioning, and the matching process will take effect. Still need to modify:

- SIFT calculates `LayerScale`, `CreateMiniMapViewport` from the matching results without changing:

  ```
  LayerScale = (ExactSize / OriginalSize) × (每块像素数 / 1024) ÷ 匹配缩放
  ```

  The matching scaling is the number of base image pixels corresponding to each pixel of the minimap. In the verification, the desert is 3.333, which is 1 times; the New Kijet City is 1.111, which is 3 times.
- Mask fixed to use Teyvat map. When the character is on another map, the candidates cannot pass the verification after filtering and the point is hidden.

## 7. Scope of influence

- Teyvat, Strata Abyss, and Abyss Palace in `TemplateMatch` mode use independent implementations and are not affected.
- The Ancient Holy Mountain, Sea of ​​the Old Sun, Temple of the Sky, and Frost Moon also use the SIFT map class in `TemplateMatch` mode, and will use the new process together.
- Route files, script interfaces and coordinate systems remain unchanged.

## 8. Implementation steps

1. Generate 334 hierarchical SIFT, surface grid and model files, check quantities and inventories. **Done**.
2. Add a matching method with geometric check to the main program and return to scaling. **Done**.
3. Access grouping hierarchies and matching when there is a previous point. **Done**.
4. Access `MiniMapRegionClassifier` and top5 processes. **Done**.
5. Access the mask and supplement the unit test. **Done**.
6. Manually update the two NuGet packages and accept them in the game.

## 9. Testing and Acceptance

- Unit test: reuse `minimap-city`, `minimap-city-4k` screenshots to verify the coordinates and 3x field of view of SIFT mode; the noise map must return failure; the model class name must be consistent with routes.
- Actual screenshots that need to be supplemented: low-texture scenes such as the surface of various countries, urban areas, multiple floors in the same group, regional boundaries, independent maps, sea surfaces, etc.
- Statistical indicators: top5 hit rate, final coordinate accuracy rate, error acceptance rate, first positioning time, memory usage. Prioritize reducing false acceptance rates.

### Actual measurement results

2026-12-16 Use C# to implement the test, and turn off full image matching:

| Project | Results |
| --- | --- |
| Screenshot of Xinjijie City | Coordinates (24356.45, 4729.92), 3x field of view, hit 29 groups -1 layer. There is no previous point for about 55 ms, and subsequent frames are about 30 ms |
| Desert screenshot | Coordinates (25028.50, 27905.33), 1x field of view, about 100 ms |
| 150 views of Teyvat surface cropped from basemap, no previous point | 149 correct, 1 miss, no wrong coordinates. The median hit time is 124~162 ms, and the longest is 762 ms |
| The same batch of views, with the previous point | 149 correct, 1 missed, and no wrong coordinates. Median time taken 18 ms |

The cropped field of view is randomly sampled based on feature points and is biased toward texture-rich locations. It cannot represent low-texture areas such as the sea surface, and does not include real picture interference.
