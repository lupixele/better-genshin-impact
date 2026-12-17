# Recognition.json writing instructions

This document explains how to write `Assets\Recognition.json` in each task directory, which is used to configure ordinary static `RecognitionObject` and load it dynamically through `RecognitionAssets.Get(...)`.

## 1. File location

Each task's own recognition configuration file is placed in:

```text
BetterGenshinImpact\GameTask\<任务名>\Assets\Recognition.json
```

For example:

```text
BetterGenshinImpact\GameTask\AutoSkip\Assets\Recognition.json
BetterGenshinImpact\GameTask\Common\Element\Assets\Recognition.json
```

The calling method is usually:

```csharp
RecognitionAssets.Get("AutoSkip", "Collect", region);
RecognitionAssets.Get("AutoFight", "Confirm", width, height);
ElementRecognition.Get("PaimonMenu", region);
```

The second parameter is the object name under `objects`.

## 2. Basic structure

```json
{
  "version": 1,
  "vars": {},
  "regions": {},
  "templates": {},
  "objects": {}
}
```

The meaning of each field:

- `version`: Configuration version number, currently written as `1`
- `vars`: Public variables for expression reuse
- `regions`: Public area expression for `roi` / `reference.bbox` to be referenced by `@别名`
- `templates`: Public template alias for `template` to reference via `@别名`
- `objects`: Identify object definition collection

## 3. A minimal example

```json
{
  "version": 1,
  "regions": {
    "topLeftQuarter": "rect(0, 0, cw / 4, ch / 4)"
  },
  "objects": {
    "PaimonMenu": {
      "type": "TemplateMatch",
      "template": "paimon_menu.png",
      "roi": "@topLeftQuarter",
      "draw": false
    }
  }
}
```

illustrate:

- `PaimonMenu` is the object name, which is also `objectName` when calling
- `type` must be exactly the same as the `RecognitionTypes` enumeration text
- `template` is the template file name
- `roi` can write expressions directly or refer to aliases in `regions`
- If you do not write `name` in the template matching scenario, the runtime name will use the template name by default, so it can usually be omitted.

## 4. Expression system

The values ​​in `roi`, `reference.bbox`, and `vars` all support expressions, and the underlying layer is parsed by NCalc.

### 4.1 Built-in variables

- `cw`: Current screenshot width
- `ch`: Current screenshot height
- `cx`: X in the upper left corner of the current screenshot area
- `cy`: Y in the upper left corner of the current screenshot area
- `s`: Resource scaling factor
  - When the screenshot width is less than 1920, `s = cw / 1920`
  - Other situations `s = 1`

### 4.2 Supported functions

- `rect(x, y, w, h)`: Create a rectangle
- `cutLeft(percent)`: intercept the left proportion area
- `cutRight(percent)`: intercept the right proportion area
- `cutTop(percent)`: intercept the upper proportion area
- `cutBottom(percent)`: intercept the lower proportion area
- `cutLeftTop(widthPercent, heightPercent)`: Capture the upper left area
- `cutRightTop(widthPercent, heightPercent)`: Capture the upper right area
- `cutLeftBottom(widthPercent, heightPercent)`: Capture the lower left area
- `cutRightBottom(widthPercent, heightPercent)`: Capture the lower right area

### 4.3 Example

```json
{
  "vars": {
    "topBarHeight": "100 * s"
  },
  "regions": {
    "inventoryTopRight": "rect(cw * 3 / 4, 0, cw / 4, topBarHeight)",
    "pageCloseWhite": "rect(cw - cw / 8, 0, cw / 8, ch / 8)",
    "leftBottom": "cutLeftBottom(0.2, 0.2)"
  }
}
```

## 5. Template aliases and zone aliases

### 5.1 Region alias

First define in `regions`:

```json
"regions": {
  "option": "rect(cw / 2, ch / 12, cw - cw / 2 - cw / 6, ch - ch / 12 - 10)"
}
```

Then reference it in the object:

```json
"roi": "@option"
```

### 5.2 Template alias

First define in `templates`:

```json
"templates": {
  "pageClose": "page_close.png"
}
```

Then reference it in the object:

```json
"template": "@pageClose"
```

Suitable for multiple objects sharing the same template, or when the template file name is relatively long.

## 6. objects common fields

Only the fields that are commonly used and supported by the current loader are listed below.

### 6.1 Common fields

- `name`
  - optional
  - runtime name
  - Template matching can usually be omitted

- `type`
  - required
  - Must be consistent with `RecognitionTypes`
  - Common values:
    - `TemplateMatch`
    - `ColorMatch`
    - `OcrMatch`
    - `Ocr`
    - `ColorRangeAndOcr`

- `roi`
  - optional
  - An expression that returns `Rect`, or `@区域别名`

- `draw`
  - optional
  - Whether to draw a debugging box

- `drawColor`
  - optional
  - Debug box color, HTML color format, such as `#FF0000`

- `drawWidth`
  - optional
  - Debug box line width

## 7. TemplateMatch field

Applies to `type = "TemplateMatch"`.

- `template`
  - required
  - Template file name, relative path or `@模板别名`

- `templateMode`
  - optional
  - Corresponds to OpenCV `ImreadModes`
  - Default `Color`

- `threshold`
  - optional
  - Match threshold
  - Default is usually `0.8`

- `use3Channels`
  - optional
  - Whether to use three-channel matching

- `templateMatchMode`
  - optional
  - Corresponds to OpenCV `TemplateMatchModes`
  - Common values:
    - `CCoeffNormed`
    - `CCorrNormed`
    - `SqDiff`

- `useMask`
  - optional
  - Whether to enable masking

- `maskColor`
  - optional
  - Mask color, HTML color format

- `maxMatchCount`
  - optional
  - Maximum number of matches
  - Leave it blank if there is no limit

- `useBinaryMatch`
  - optional
  - Whether to binarize first and then match

- `binaryThreshold`
  - optional
  - Binarization threshold

Example:

```json
"SubmitGoods": {
  "type": "TemplateMatch",
  "template": "submit_goods.png",
  "roi": "rect(0, 0, cw / 2, ch / 3)",
  "threshold": 0.9,
  "use3Channels": true,
  "templateMatchMode": "CCorrNormed",
  "draw": true
}
```

## 8. ColorMatch / ColorRangeAndOcr field

Suitable for color range recognition related scenarios.

- `colorCode`
  - optional
  - Corresponds to OpenCV `ColorConversionCodes`
  - Common values:
    - `BGR2RGB`
    - `BGR2HSV`
    - `BGR2GRAY`

- `lowerColor`
  - optional
  - Color lower bound
  - Supports 1 to 4 numbers

- `upperColor`
  - optional
  - Color upper bound
  - Supports 1 to 4 numbers

- `matchCount`
  - optional
  - At least the number of pixels hit

Example:

```json
"SomeColorMark": {
  "type": "ColorMatch",
  "roi": "rect(0, 0, cw / 4, ch / 4)",
  "colorCode": "BGR2HSV",
  "lowerColor": [90, 80, 80],
  "upperColor": [130, 255, 255],
  "matchCount": 10
}
```

## 9. OCR / OcrMatch field

Applies to `type = "Ocr"` or `type = "OcrMatch"`.

- `ocrEngine`
  - optional
  - Corresponds to `OcrEngineTypes`
  - Currently usually write `Paddle`

- `text`
  - optional
  - Target text for OCR result filtering

- `replace`
  - optional
  - OCR misrecognition replacement table

- `allContains`
  - optional
  - Success is achieved if all text is included

- `oneContains`
  - optional
  - Success is achieved if any text is included

- `regex`
  - optional
  - Regular expression list
  - The current implementation requires that all regular expressions in the list are hit

Example:

```json
"PlayingText": {
  "type": "OcrMatch",
  "roi": "rect(100 * s, 35 * s, 85 * s, 35 * s)",
  "oneContains": [
    "播放",
    "暂停",
    "继续"
  ],
  "draw": true
}
```

`replace` Example:

```json
"replace": {
  "播放": ["播故", "搰放"],
  "继续": ["绫续"]
}
```

## 10. reference field

`reference` is used to record the source information of the template screenshot, which facilitates subsequent positioning and expansion based on the reference size or original bounding box.

Fields:

- `size`
  - Format `[width, height]`
  - Indicates the template source screenshot size

- `bbox`
  - An expression that returns `Rect`
  - Represents the bounding box of the template in the source screenshot

Example:

```json
"reference": {
  "size": [1920, 1080],
  "bbox": "rect(1680, 32, 180, 72)"
}
```

## 11. search field

`search` Used to describe the reference canvas search box, responsive anchors, and additional expansion areas.
Reference canvas search will only work if the object has both `reference.size` and `reference.bbox` configured, and no explicit `roi`.

Fields:

- `anchor`
  - Corresponds to `SearchAnchorMode` enumeration name
  - Available values: `Auto`, `TopLeft`, `TopRight`, `BottomLeft`, `BottomRight`, `Center`
  - `Auto` Simulates the responsive layout of the game UI according to the area where `reference.bbox` is located

- `box`
  - optional
  - An expression that returns `Rect` can also be written as `@区域别名`
  - Use the reference canvas coordinate system corresponding to `reference.size`
  - Uses exactly the same scaling and anchoring transformations as `reference.bbox`
  - If left blank, use `reference.bbox` as the basic search box

- `expand`
  - Format `[width, height]`
  - Indicates that after converting to the current screenshot, the left and right expansion will be `width` pixels, and the top and bottom expansion will be `height` pixels.
  - When not filled in, it will expand by 10px on all sides by default
  - When `expandPercent` is configured, neither this field nor the default 10px will take effect.

- `expandPercent`
  - Optional, the value is the decimal proportion directly involved in the calculation, for example `0.05` means 5%
  - The left and right are based on the current screenshot width, and the top and bottom are based on the current screenshot height.
  - Parameter order follows XAML `Thickness`
    - `[all]`: Use the same proportions on all four sides
    - `[horizontal, vertical]`: left, right, up and down
    - `[left, top, right, bottom]`: left, up, right, down
  - Only 1, 2, 4 finite and non-negative numbers are allowed, which can be greater than `1`
  - Prioritizes pixels `expand`; explicitly writing `[0]` means no expansion

Example:

```json
"search": {
  "anchor": "Center",
  "expand": [120, 80]
}
```

Example with independent search box and asymmetric percentage expansion:

```json
"reference": {
  "size": [1920, 1080],
  "bbox": "rect(1680, 32, 48, 48)"
},
"search": {
  "anchor": "TopRight",
  "box": "rect(1540, 0, 380, 160)",
  "expandPercent": [0.02, 0.01, 0.03, 0.01]
}
```

`expandPercent` in the above example is explained by "left, top, right, bottom": the left side extends the screenshot width by 2%, the upper side extends the screenshot height by 1%, the right side extends the screenshot width by 3%, and the lower side extends the screenshot height by 1%.

## 12. Recommended writing method

- Ordinary template matching objects are given priority and only write `type`, `template`, `roi`, `threshold`
- Reused areas will be drawn first `regions`
- Reused templates will be drawn first `templates`
- The ROI that can be described by expressions should be written into JSON as much as possible, no longer hard-coded in C#
- Ordinary static objects should no longer fall back to the `XXXAssets` field for caching. Call `RecognitionAssets.Get(...)` directly.
- Template matching objects usually do not require handwriting `name`

## 13. Scenarios where it is not recommended to put JSON

The following are still better left in C#:

- Requires runtime variable substitution, and the sources of variables are complex
- Need to dynamically splice multiple Mat/template lists
- Need to rely on special OpenCV preprocessing logic
- Need to rely on external configuration, business status or complex process control
- ROI is not a simple expression, but is linked to multiple runtime objects

Such objects can remain in corresponding task classes or dedicated helpers.

## 14. Troubleshooting suggestions

If the loading fails, the current log will output something like:

```text
Recognition 加载失败: Collect @ 1920x1080, file=...
Recognition 构建失败: Collect @ 1920x1080
```

It is recommended to check first:

1. Is `type` exactly the same as the enumeration name?
2. Whether `templateMatchMode`, `templateMode`, `colorCode`, `ocrEngine`, `anchor` are exactly the same as the corresponding enumeration names
3. `template` Whether the referenced template file or template alias exists
4. Whether the expression `roi` / `bbox` can return `Rect`
5. Whether the names referenced by `@区域别名`, `@模板别名`, `vars` exist
6. `lowerColor` / `upperColor` Whether the array length is between 1 and 4

## 15. A more complete example

```json
{
  "version": 1,
  "vars": {
    "topBarHeight": "100 * s"
  },
  "regions": {
    "topLeftQuarter": "rect(0, 0, cw / 4, ch / 4)",
    "inventoryTopRight": "rect(cw * 3 / 4, 0, cw / 4, topBarHeight)"
  },
  "templates": {
    "menu": "paimon_menu.png"
  },
  "objects": {
    "PaimonMenu": {
      "type": "TemplateMatch",
      "template": "@menu",
      "roi": "@topLeftQuarter",
      "threshold": 0.8,
      "draw": false
    },
    "Inventory": {
      "type": "TemplateMatch",
      "template": "inventory.png",
      "roi": "@inventoryTopRight",
      "draw": false
    },
    "ConfirmText": {
      "type": "OcrMatch",
      "roi": "rect(cw / 2, ch / 2, 200 * s, 80 * s)",
      "oneContains": ["确认", "确定"]
    }
  }
}
```
