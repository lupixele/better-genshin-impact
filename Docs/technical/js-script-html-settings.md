# JS script HTML settings page development guide

For BetterGI JS script authors. Explain how to write your own HTML settings interface for scripts, as well as the interface and page running environment provided by BetterGI.

- Applicable version: BetterGI including HTML settings page function (the first official version is subject to the release notes). Older versions ignore `settings_html`, see [Section 7](#7-与-settings_ui-共存兼容旧版本).
- See [Design Document](../design/js-script-html-settings.md) for implementation and design trade-offs. This article only writes what the author needs to know.

## 1. Overview

Previously, scripts could only declare a fixed set of controls using `settings_ui` (usually `settings.json`), and BetterGI generated the form, hereafter referred to as the "base form". The HTML settings page allows you to use HTML, CSS and JS to implement the entire settings interface yourself: grouping, tab pages, conditional display, input validation, list editing, and description pictures can all be done.

BetterGI is only responsible for three things:

1. Display your page in a window;
2. Pass the saved settings to the page via `/__bgi/settings` and receive the new settings submitted by the page;
3. Save the settings to their original location. When the script is running, it is still read through the global variable `settings`, and `main.js` does not need to be changed.

You only need to know how to use `fetch`, there is no need to introduce SDK, configure tokens or handle cross-domain.

## 2. Quick start

### 2.1 Directory structure

```text
MyScript/
├─ manifest.json
├─ main.js
├─ settings.json          可选：基础表单，旧版本 BetterGI 使用
└─ settings/
   └─ index.html          HTML 设置页
```

### 2.2 manifest.json

```json
{
  "manifest_version": 1,
  "name": "自动采集示例",
  "version": "1.0.0",
  "main": "main.js",
  "settings_html": "settings/index.html"
}
```

### 2.3 settings/index.html

Below is a complete and usable settings page, which can be directly copied and modified:

```html
<!doctype html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8">
  <title>自动采集示例设置</title>
  <style>
    :root { color-scheme: light dark; font-family: "Microsoft YaHei UI", sans-serif; }
    body { margin: 24px; }
    label { display: block; margin-bottom: 12px; }
    #message { margin-left: 8px; }
  </style>
</head>
<body>
  <label>采集轮数 <input id="rounds" type="number" min="1" max="99"></label>
  <label><input id="skipBoss" type="checkbox"> 跳过首领</label>
  <button id="save">保存</button>
  <button id="saveAndClose">保存并关闭</button>
  <span id="message"></span>

  <script>
    const $ = id => document.getElementById(id);
    let settings = {};

    // 读取已保存的设置；从未保存时是 {}，默认值由页面自己决定
    async function load() {
      const res = await fetch("/__bgi/settings");
      settings = await res.json();
      $("rounds").value = settings.rounds ?? 3;
      $("skipBoss").checked = settings.skipBoss ?? false;
    }

    // 提交完整的设置对象；以读取到的对象为基础修改，不会删掉页面没有展示的键
    async function save() {
      const rounds = Number($("rounds").value);
      if (!Number.isInteger(rounds) || rounds < 1 || rounds > 99) {
        $("message").textContent = "采集轮数必须是 1 到 99 的整数";
        return false;
      }
      const next = { ...settings, rounds, skipBoss: $("skipBoss").checked };
      const res = await fetch("/__bgi/settings", { method: "POST", body: JSON.stringify(next) });
      if (!res.ok) {
        $("message").textContent = (await res.json()).error;
        return false;
      }
      settings = next;
      $("message").textContent = "已保存";
      return true;
    }

    $("save").onclick = save;
    $("saveAndClose").onclick = async () => {
      if (await save()) await fetch("/__bgi/close", { method: "POST" });
    };
    load();
  </script>
</body>
</html>
```

### 2.4 main.js

Read in the same way as the base form:

```js
const rounds = Number(settings.rounds ?? 3);
const skipBoss = settings.skipBoss === true;
```

Put the script into `User/JsScript/MyScript`, add it to the scheduler's configuration group, right-click and select "Modify JS Script Custom Configuration" to open this page.

## 3. manifest field `settings_html`

`settings_html` is the relative path under the project root directory, pointing to the entry HTML file. The directory where the entrance is located is called "Settings Page Directory", which is the root directory of the page website:

| Writing method | Set page directory | Correspondence of `/style.css` in the page |
| --- | --- | --- |
| `"settings/index.html"`(recommended) | `MyScript/settings/` | `MyScript/settings/style.css` |
| `"settings.html"` | `MyScript/` (entire project) | `MyScript/style.css` |

Path rules (if not met, the settings page cannot be opened and the reason will be prompted):

- It can only be a relative path, and the separator can be `/` or `\`;
- It cannot contain `..`, `.` segments, cannot end with `.` or a space, and cannot use Windows reserved names such as `CON`, `NUL`, `COM1`, etc.;
- The extension must be `.html` or `.htm`;
- There cannot be symbolic links or directory joins on the path;
- The entry file must exist.

These rules are only checked when opening the settings and adding scripts from the repository. Wrong writing will not affect the running of the script.

The page address is in the shape of `https://ss-xxxxxxxxxxxxxxxx.bettergi.local/index.html`. The host name is determined by the project location. Do not hard-code it in the code. Always use an absolute path or a relative path starting with `/`.

## 4. Interface reference

All interfaces are under reserved path `/__bgi/` and are handled by BetterGI inside the window and not through the network. A subdirectory named `__bgi` in the settings page directory will not be served to the page.

| Methods and paths | Purpose |
| --- | --- |
| `GET /__bgi/settings` | Read saved settings |
| `POST /__bgi/settings` | Save settings |
| `GET /__bgi/context` | Read context (optional) |
| `POST /__bgi/close` | Close settings window |

Other `/__bgi/` addresses return 404; the paths in the above table return 405 when using other methods.

### 4.1 Read settings

```http
GET /__bgi/settings
```

Returns the saved settings object itself (excluding one layer), or returns `{}` if it has not been saved:

```json
{ "rounds": 5, "skipBoss": true }
```

The latest value is read with each request, and the new value can be seen by refreshing the page after saving. BetterGI will not fill in the default value in `settings_ui` for you.

### 4.2 Save settings

```http
POST /__bgi/settings

{ "rounds": 5, "skipBoss": true }
```

- The request body is a complete setting object, and the saved value will be completely replaced. Keys not included in the request will be deleted.
- Parse according to UTF-8 JSON, do not check `Content-Type`, `fetch` and do not need to write request headers.
- The request body must be a JSON object, no more than 1 MB, no more than 32 levels of nesting, and no redundant content behind the object.
- Strings are saved as they are, and strings in ISO time format will not be converted into dates.
- Each successful save will take effect immediately. It can be saved multiple times or automatically saved after each modification.
- Without pressing `settings_ui` to verify, the key and value types are your responsibility.

The responses are all JSON:

| status code | situation | response body |
| --- | --- | --- |
| 200 | Saved | `{ "ok": true }` |
| 400 | Not a valid JSON, the root is not an object, the nesting is too deep, there is redundant content | `{ "ok": false, "error": "原因" }` |
| 409 | BetterGI refuses to write, for example, the configuration group where the script is located cannot be found, or the task plan verification fails | Same as above |
| 413 | Request body exceeds 1 MB | Same as above |
| 500 | Other errors occurred while writing, such as the configuration file being occupied | Same as above, detailed reasons are in the BetterGI log |

`error` is a Chinese description for users, which can be displayed directly on the page.

### 4.3 Reading context

```http
GET /__bgi/context
```

```json
{
  "apiVersion": 1,
  "mode": "edit",
  "host": "scheduler",
  "script": { "name": "自动采集示例", "version": "1.0.0" },
  "bgi": { "version": "0.67.0" },
  "theme": "dark",
  "language": "zh-Hans"
}
```

| Field | Meaning |
| --- | --- |
| `apiVersion` | Interface version, currently `1`. Increased when there are incompatible changes |
| `mode` | `create`: When adding a task in Pulonia and the task has not been added to the plan; in other cases, it is `edit` |
| `host` | Open the setting entrance: `scheduler` (scheduler) or `pulonia` (task plan, new one-stop) |
| `script` | `name` and `version` in manifest |
| `bgi.version` | BetterGI version |
| `theme` | BetterGI's theme when opening window, `light` or `dark` |
| `language` | BetterGI interface language, such as `zh-Hans`, `zh-Hant`, `en`, `ja` |

You don't need to call it when you don't need this information.

### 4.4 Close window

```http
POST /__bgi/close
```

Returns `{ "ok": true }` and the window is then closed.

`window.close()` can also close the window, but the browser only allows pages with no jump history to close themselves: once the page jumps (for example, linking from `index.html` to `advanced.html`), `window.close()` will be ignored. **It is recommended to use `POST /__bgi/close` uniformly. **

### 4.5 Reusable encapsulation

You can put the following code into the settings page directory, such as `settings/bgi.js`, and use `<script src="bgi.js"></script>` to introduce it:

```js
// BetterGI HTML 设置页接口的简单封装
window.bgiSettings = {
  // 读取已保存的设置
  async load() {
    const res = await fetch("/__bgi/settings");
    if (!res.ok) throw new Error(`读取设置失败（HTTP ${res.status}）`);
    return res.json();
  },
  // 保存完整的设置对象；失败时抛出带中文原因的错误
  async save(settings) {
    const res = await fetch("/__bgi/settings", { method: "POST", body: JSON.stringify(settings) });
    if (res.ok) return;
    const body = await res.json().catch(() => ({}));
    throw new Error(body.error ?? `保存失败（HTTP ${res.status}）`);
  },
  // 读取上下文
  async context() {
    const res = await fetch("/__bgi/context");
    return res.ok ? res.json() : null;
  },
  // 关闭设置窗口
  close() {
    return fetch("/__bgi/close", { method: "POST" });
  },
};
```

## 5. Page running environment

The settings page runs in WebView2 (Chromium core) inside a BetterGI window and is treated as an untrusted third-party page.

### 5.1 Window

- Modal window, default 760×640, minimum 480×360, user can adjust the size, the page needs to adapt to different widths.
- There is only your page in the window, and BetterGI does not add "OK" or "Cancel" buttons. The user can click the close button on the title bar at any time.
- After each successful save, the title bar displays "HH:mm:ss saved".
- When closing the window, BetterGI does not know if there are any unsaved modifications on the page and will not prompt you. Please display the save status on the page, or automatically save after modification.
- When the entry fails to load (for example, the file does not exist), an error message is displayed at the top of the window.

### 5.2 Available

| Capabilities | Description |
| --- | --- |
| Set files in the page directory | Reference with relative paths or paths starting with `/` |
| Inline `<script>`, `<style>`, `eval` | Allowed, packaged Vue, React and other frameworks can also be used |
| `data:`, `blob:` | can be used for images, fonts, media, `blob:` can be used for Worker |
| `localStorage`, `IndexedDB` | Each script is a separate copy, and the same script will still be there next time it is opened. It is only suitable for saving the interface state (such as the last opened tab). The setting value must be saved through the interface. The script cannot read the web page storage |
| `alert`, `confirm`, `prompt` | Available |
| Dark and light themes | Using CSS `@media (prefers-color-scheme: dark)`, BetterGI is set according to the current theme; you can also read `theme` in the context |
| http(s) link with `target="_blank"` | Open in system browser, suitable for tutorial links |
| F5, F12 | Reload the page and open developer tools |

### 5.3 Not available

| Limitations | Performance |
| --- | --- |
| Accessing the external network (CDN, online fonts, online API) | The request failed (`Failed to fetch`) and the resource could not be loaded. All files must be placed in the settings page directory |
| Access native services (`127.0.0.1`, `localhost`, including BetterGI’s external access services) | Same as above |
| WebSocket | Unable to connect |
| `<iframe>`, `<object>`, `<embed>` | Not loading |
| Jump to other websites (without `target="_blank"` external links, `location.href = "https://..."`) | Canceled, the page remains the same |
| Download file | Canceled |
| `<form method="post">` Submitted to `/__bgi/settings` | Form encoding is not JSON, returns 400. Please use `fetch` |
| `chrome.webview.postMessage`, `chrome.webview.hostObjects` | Not available |
| `http_allowed_urls` in `manifest` | Does not apply to settings page |

### 5.4 Available file types

Files with extensions not in the table below return 404:

| Type | Extension |
| --- | --- |
| Page, script, style | `.html` `.htm` `.js` `.mjs` `.css` |
| Data | `.json` `.map` `.txt` |
| Picture | `.svg` `.png` `.jpg` `.jpeg` `.gif` `.webp` `.ico` |
| Font | `.woff` `.woff2` `.ttf` `.otf` |
| Others | `.wasm` `.mp3` `.ogg` `.wav` `.mp4` `.webm` |

### 5.5 Size Limitation

| Limitations | Values ​​| Applicable |
| --- | --- | --- |
| Single file | 10 MB, returns 404 if more | All scripts |
| Set the number of page directory files | 500 | Scripts added to Pulonia from the script repository |
| Set total page directory size | 20 MB | Same as above |

The warehouse script needs to extract the settings page directory when opening the settings, so there is an overall limit; if the script is added beyond the limit, it will be rejected. When the entry is placed directly in the project root directory, the entire project (including identification materials) is considered the settings page directory, which can easily exceed the limit. **It is recommended to put the settings page into a separate subdirectory**.

## 6. Reading the setting value in the script

### 6.1 Save location

| Entrance | Save Location |
| --- | --- |
| Scheduler | Configuration group file `User/ScriptGroup/{配置组}.json`, one copy for each script in each configuration group |
| Pulonia (task plan, new one-stop) | Task node parameters `settings`, one copy for each task |

The same script has its own settings in different configuration groups or different tasks. When the script is running, it always reads the copy corresponding to this run.

### 6.2 Type of value

| set value | in `main.js` |
| --- | --- |
| String, Boolean | Use directly |
| Number | can be used directly; when the basic form is provided at the same time, `input-text` will be saved as a string. It is recommended to use `Number(settings.xxx)` to read |
| Missing key | `undefined`, use `??` to provide default value |
| Arrays and nested objects | are .NET objects, not JS arrays or objects. Writing methods such as `length`, `map`, and `JSON.stringify` are not available; the specific types of different entries are also different |

When you need to save a list or structured data, **save it as a JSON string**:

```js
// 设置页
next.routes = JSON.stringify([{ name: "蒙德", count: 3 }, { name: "璃月", count: 2 }]);

// main.js
const routes = JSON.parse(settings.routes ?? "[]");
```

in addition:

- The script is not case sensitive when reading `settings.xxx`, do not use keys that only differ in case.
- New settings saved while the script is running will not take effect until the next time it is run.

## 7. Coexists with `settings_ui` and is compatible with older versions

Both can be declared at the same time:

```json
{
  "settings_ui": "settings.json",
  "settings_html": "settings/index.html"
}
```

| BetterGI | `settings_ui` | `settings_html` | When opening settings |
| --- | --- | --- | --- |
| Support HTML settings page | Yes | Yes | Open the HTML settings page; if it cannot be opened, the reason will be prompted and the basic form will be used instead |
| Support HTML settings page | None | Yes | Open the HTML settings page; only prompt the reason if it cannot be opened |
| Support for HTML settings page | Yes | No | Basic form (same as before) |
| Old version | Yes | Yes | Basic form |
| Old version | None | Yes | Prompt "This script does not provide custom configuration" |

The HTML settings page cannot be opened: the Microsoft Edge WebView2 runtime is not installed, the `settings_html` path is illegal, the entry file does not exist, and the settings page directory of the warehouse script exceeds the limit.

Both read and write the same set value. When provided at the same time, please make the key name and value type consistent, otherwise the basic form may not be displayed correctly:

| `settings_ui` Type | The value that the HTML settings page should save |
| --- | --- |
| `input-text` | String (numbers can also be saved as strings, or read with `Number()` in `main.js`) |
| `select` | String, the value is one of `options` |
| `cascade-select` | String, the value is the second-level option |
| `checkbox` | Boolean |
| `multi-checkbox` | String array, the elements are values ​​in `options` (the scheduler will delete values ​​that are not in `options` before running) |

When the basic form is opened, the default value of `settings_ui` will be written into the settings, but the HTML settings page will not, so both the page and `main.js` must handle the "key does not exist" situation.

When you only want to support a new version, you can use `bgi_version` to declare the minimum version in the manifest. BetterGI with a version lower than this will record an error log when loading the script to remind users to update.

## 8. Where does the user open the settings?

| Entrance | Operation | Description |
| --- | --- | --- |
| Scheduler | Right-click the script in the configuration group → "Modify JS script custom configuration" | Write the configuration group file immediately after each save |
| Task Schedule | Node's "Edit Configuration" → "Script Custom Settings" | Each save is an undoable edit |
| Task plan, new one-stop | Add JS task, after confirming in the add pop-up window | `mode` is `create`. When closing the page, use the last saved value to add the task; when it is not saved even once, BetterGI asks the user whether to add it anyway |

When running the script directly on the "JS Script" list page, there is no entry set and the setting is empty. Scripts that declare settings will prompt the user to add them to the scheduler before modifying the settings.

## 9. Debugging

### 9.1 Debugging in BetterGI

- Place the script in `User/JsScript/{目录}` and open the settings via the scheduler. The page file is read directly from the disk every time without caching. After modification, you can see the effect by pressing **F5** in the settings window.
- Press **F12** to open the developer tools, and you can view the `error` returned by the console, network requests, and interfaces.
- For scripts added to Pulonia from the script repository, the page comes from the version that was fixed when added. Modifying the files in the repository will not take effect immediately. You need to update the repository and confirm the updated resource version in the task plan.

### 9.2 Debugging in a normal browser

You can use any static server to open the settings page directory as the root directory, and then place two simulation files:

```text
settings/
├─ index.html
└─ __bgi/
   ├─ settings      内容为一个 JSON 对象，例如 {"rounds":5}
   └─ context       可选，内容参考 4.3 节
```

```powershell
# 在设置页目录中启动静态服务器，然后访问 http://localhost:8000/index.html
cd MyScript/settings
python -m http.server 8000
```

BetterGI will not provide the files in the `__bgi` subdirectory to the page, and these two files can remain in the release package.

The static server does not support `POST`, and the save will fail. You can determine whether it is in BetterGI by the host name, and change it to print in the browser:

```js
const inBetterGI = location.hostname.endsWith(".bettergi.local");
if (!inBetterGI) {
  bgiSettings.save = async settings => console.log("模拟保存", settings);
  bgiSettings.close = async () => console.log("模拟关闭");
}
```

## 10. Pre-release inspection

- [ ] `settings_html` points to the entry in the subdirectory, such as `settings/index.html`
- [ ] All scripts, styles, images, and fonts are in the settings page directory, without referencing CDN or online resources.
- [ ] The setting page directory should not exceed 500 files and 20 MB, and a single file should not exceed 10 MB.
- [ ] Modify based on the read settings when saving, and submit the complete object
- Both [ ] page and `main.js` handle the case where the key does not exist
- [ ] Save lists and structured data as JSON strings
- [ ] When saving fails, `error` is displayed to the user; it can be seen on the page whether it has been saved or not.
- [ ] Close the window using `POST /__bgi/close`
- [ ] Checked layout in dark, light themes and smaller window sizes
- [ ] Provide `settings_ui` when compatibility with older versions is required, and the key name and type are consistent.
- [ ] Open and save once in the scheduler and task plan, and actually run the script to confirm the read value

## 11. FAQ

**When opening the settings, it prompts "The settings page specified by the manifest does not exist." **
Check the path and case of `settings_html`. The path is relative to the project root directory (the directory where `manifest.json` is located), not relative to the settings page directory.

**The page is blank, or the styles and images are not loaded. **
Press F12 to view the console. Common reasons: CDN or online fonts are referenced; the file extension is not in the list in Section 5.4; the file is outside the settings page directory (for example, the entry is in `settings/`, but `../assets/a.png` is referenced).

**Save returns 400. **
The request body must be a JSON object. Check whether `JSON.stringify` is used, whether an array or string is submitted, whether `<form>` is used to submit directly.

**The save was successful, but the script still read the old value. **
Confirm that you are running the script in the same configuration group or the same task; the value saved during the script running will not take effect until the next time it is run; whether the key name is consistent with `main.js`.

**`window.close()` No response. **
After the page jumps, the browser will ignore `window.close()` and use `POST /__bgi/close` instead.

**Some settings are missing after saving. **
Saving is a total replacement. Before submitting, please modify based on the object read by `GET /__bgi/settings` instead of only submitting the fields displayed on the page.

**Can I request network data in the settings page, such as reading the activity list online? **
Not currently, the settings page prohibits access to external networks. Data can be published with the script or retrieved by `main.js` at runtime.
