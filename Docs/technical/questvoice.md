#Auto dubbing

Automatic dubbing recognizes the dialogue text and character names in the Genshin Impact screen, and then hands the lines to a text-to-speech (TTS) engine to read them. It is suitable for use in branch lines and world tasks without official dubbing, and can also set different voices for different characters.

It reuses BetterGI's existing screenshots, does not open a new screenshot maker, does not select dialogue options for you, and does not automatically wait for the voice to finish before advancing the plot. It does not determine whether the current line has been officially dubbed, nor will it automatically turn off the game's original sound; there may be sound overlap in the audio dialogue.

This article applies to the version where "Auto Dubbing" is located on the "Real-time Trigger" page. Please refer to the official[Quick Start](https://www.bettergi.com/quickstart.html) for software installation, game settings and screenshot methods. This page describes the current interface and usage steps. It does not mean that all resolutions, engines and game scenarios have been verified.

## Function entry

For automatic dubbing, navigate to the "Real-time Trigger" page on the left. After "Automatic Plot", there is an expandable card:

| Location | Purpose |
| --- | --- |
| Card switch | After opening, the screenshot will automatically start and stop, no need to click to start |
| Card expansion content | Current status, processing progress, dialogue and voice lines being processed, recent events; "Settings..." "Verify Configuration" "Open Log" "Open Log Directory" buttons |
| Settings window · Engine and sound line | 4 engines are listed on the left, ★ is the default engine; the connection, sound, parameters, sound line and audition of the selected engine are configured on the right side |
| Settings window · Character | Character voice switch, default NPC voice, narration voice, traveler, character list |
| Settings window · Recognition | OCR description, sampling interval |
| Settings window · Advanced | Network timeout, processing when character voice lines cannot be found, character directory files and their import and export |

### When to run

After the switch is turned on, the start and stop cycles of automatic dubbing are consistent with other real-time triggering functions:

| Situation | Automatic dubbing |
| --- | --- |
| Screenshotter startup | Start |
| One-stop, JS script and other independent tasks are running | Stop and automatically resume after the task ends |
| Pause hotkeys, combat, teleport, select F option | Does not recognize the screen, continue after the end |
| Pause while the settings window is open, and continue with new settings after closing the window |
| Screenshotter stops, game exits | Stop |

When it is not running, the card status will explain the reason, such as "closed", "waiting to start the screenshot maker", "independent task running, paused", "setting window open, paused".

## Preparation before use

1. Configure Genshin Impact and BetterGI according to the official quick start, and confirm that the software can obtain the game screen. It is recommended to start with Simplified Chinese, the common 16:9 resolution and default brightness to avoid filters or overlays that block the dialogue.
2. Bind Genshin Impact on the BetterGI startup page and start taking screenshots. Automatic dubbing borrows this screenshot pipeline and will not run when the screenshot maker is not started.
3. Select an available speech engine. OCR directly uses BetterGI's global OCR and its settings, without the need to prepare additional models.
4. If automatic plot is enabled, turn off quick skip as needed. When dialogue is displayed for too short a time, it may be too late to complete recognition or synthesis. Automatic dubbing will not change the automatic plot configuration for you. Please see the official [automatic plot and invitation](https://www.bettergi.com/feats/timer/skip.html) description for specific options.

> The official [Resolution Support](https://www.bettergi.com/feats/append/resolution.html) introduces the general adaptation of various functions. The dialogue area of ​​​​automatic dubbing will also be affected by UI scaling, DPI and special dialogue layout. It cannot be assumed that all proportions can be recognized normally.

### OCR

Automatic dubbing directly uses BetterGI's global OCR, with no own OCR model or device settings, and no need to download or place model files:

- **Model**: Follow "Settings → OCR Configuration → PaddleOCR Model". The default `V4Auto` is selected according to the game language, and PP-OCRv4 is used in Simplified Chinese. If there are rare characters in a person's name that are often unrecognizable, you can change to `V6`; this will also affect other BetterGI functions that use OCR.
- **Device**: Follow "Settings → Hardware Acceleration". When "OCR uses CPU" is turned on (default), it runs on the CPU; when turned off, it runs on the device selected for hardware acceleration. CPU, DirectML, CUDA, and OpenVINO can all be used.
- If the OCR model or game language is modified while dubbing is running, the new model will be used for the next recognition without the need to turn the switch back on.

Global OCR is shared by multiple functions, and dubbing may recognize lines a little later if other functions are also recognizing them during a conversation.

The sampling interval in “Settings Window → Identification” defaults to `150` milliseconds and can be set to `50～500` milliseconds. It only determines the sampling interval from the existing screen in the screenshot, and does not take additional screenshots. When recognition is slow, you can first turn off "OCR Use CPU" and use the graphics card, and then increase the sampling interval appropriately.

## First time use

Taking VOICEVOX as an example below, you need to install and start the VOICEVOX engine yourself first. There is no need to prepare GPT-SoVITS role weights.

1. Complete the game screenshot preparation above.
2. Find the "Automatic Dubbing" card on the "Real-time Trigger" page, expand it and click "Settings..." to open the settings window.
3. Select "VOICEVOX" on the left side of the "Engine and Voice" page and confirm that the Base URL is consistent with the started service.
4. Click "Refresh Sound List" and select the sounds/styles that have been installed on the server. When there is no sound, check whether VOICEVOX is started, whether the address is correct and whether the sound library has been installed.
5. Enter a short paragraph of text in "Listen to text" and click "Listen to current engine sound". Make sure you can hear the sound before continuing.
6. Click "Set as Default Engine" in the upper right corner, and ★ will appear before the engine in the list on the left. When you just want all characters to use the same voice for the first time, you can turn off "Enable Character Voices" on the "Characters" page.
7. Close the settings window and turn on the card switch. When the screenshot maker is started, the card status changes to Running; then it enters a game dialogue that displays for a long time.
8. Observe the current dialogue, characters, actual voices, and processing progress in the card. If the content is not recognized or there is no sound, press [FAQ](#常见问题) below to check one by one.

> Selecting an engine in the left list only switches the object being edited and does not change the default engine. The default engine for official dubbing is the one with ★, use "Set as Default Engine" to change it.

## Running information in the card

Normal processing goes through the following stages and the card is displayed with 6 nodes:

```text
对话界面 → OCR → 角色 → 声线 → 合成 → 播放
```

A description of the current stage is displayed below the node. The "Current" column displays the character being processed, the actual voices used, dialogue text, and synthesis and playback status; the "Recent Events" retains the last 8 key feedbacks. When you need complete information, use Open Log or Open Log Directory. The floating log only displays brief status, and more detailed diagnosis is in the file log.

"Verify configuration" performs a static check of files and routes, and the results are displayed in the card status area. It does not mean that model inference, service synthesis or sound card playback have been completed; please combine "Verification" on the "Advanced" page, engine audition, and specific error judgment at startup.

## Select speech engine

| Engine | Preparations before use | Sound configuration | Playback method |
| --- | --- | --- | --- |
| GPT-SoVITS | Run your own compatible `api_v2` service with GPT/SoVITS weights and reference audio | Add a new voice and fill in the weights and reference audio, then assign it to a character or default NPC | Full composition; optional experimental sentence streaming |
| VOICEVOX | Self-running VOICEVOX engine and sound library | Refresh sounds/styles, or fill in the Style ID | Play after complete synthesis |
| vits-simple-api | Compatible services and models that run by themselves | Select the service sound, or fill in the ID such as `VITS:0`, `BERT-VITS2:0`, etc. | Play after complete synthesis |
| OpenAI compatible voice API | Service address, models and sounds available on the server, fill in the Key if necessary | Select local suggestions or fill in the Voice ID manually | Play after complete synthesis |

The program will not install the aforementioned external engines, automatically download dubbing weights, or upload local models to the remote end. Please prepare resources according to the usage conditions of each engine and sound.

### Common operations for other engines

1. Select the engine to be configured on the left side of the "Engine and Sound" page.
2. For engines with service addresses, fill in the "Local/Default Base URL"; when remote service is required, fill in the "Remote Base URL" and turn on "Use Remote Instance". The two addresses are reserved separately.
3. Select a sound, fill in the parameters actually supported by the engine, and then verify through "Listen to the current engine sound".
4. To make this voice assignable to a character, fill in the "Voice Name (optional)" and click "Add as Voice". When the name is not filled in, the current sound name is used.
5. Go to the Roles page to complete the assignment of roles or default NPCs. Simply adding as a voice will not automatically replace the default NPC or a character's voice.

In "Voices of this engine", you can select the added voices, modify the names or sound IDs, or delete the voices that are no longer used. Voice lines that are still referenced by travelers, characters, default NPCs or narrators cannot be deleted directly and need to be dereferenced first.

The server-side sound lists of VOICEVOX and VITS need to be actively clicked to refresh; the local suggestions of the OpenAI-compatible speech API will be automatically loaded when the engine is selected and the model is modified. Being able to list sounds does not mean that the synthesis has been verified, and auditions are still required.

#### VOICEVOX

The default local address is `http://127.0.0.1:50021/`, which is subject to the actual service port. Select a sound/style after refreshing, or fill in a non-negative integer Style ID. Supports speed multiplier `0.5～2` and pitch `-0.15～0.15`. Terms of use and attribution requirements for sounds are specified by the corresponding sound library.

#### vits-simple-api

The default local address is `http://127.0.0.1:23456/`. Currently adapting text synthesis for VITS and BERT-VITS2, the sound ID consists of the model type and number. Fill in the optional API Key according to the service requirements, select the language and the speed multiplier of `0.5～2`.

The language options here control the dubbing service and will not automatically enable game screen recognition to support the same language. Other VITS model types cannot be deemed to be supported by the client just because they exist on the server.

#### OpenAI Compatible Speech API

Fill in the full Base URL required by the service, retaining the necessary path prefix, such as `https://服务器/v1/`. Then fill in the models currently available on the server, Voice ID, and API Key required by the service.

The models and sound examples in the interface are only input suggestions and do not mean that the service currently supports them; self-built compatible services can fill in custom IDs. Supports WAV, MP3, and PCM responses interpreted in 24 kHz, mono, 16-bit PCM with a speed multiplier range of `0.25～4`. Address format check does not mean successful authentication and needs to be confirmed by audition.

## GPT-SoVITS

### Connection service

First start the compatible GPT-SoVITS `api_v2` HTTP service yourself, and then select GPT-SoVITS on the left side of the "Engine and Sound" page. The local default address is `http://127.0.0.1:9880/`, which should be subject to the actual startup parameters.

When you need a remote instance, turn on "Use remote instance (local and remote addresses are reserved separately)", and then fill in the remote address in "Service Address". When this switch is turned on or off, the address box will switch between displaying the local or remote address. Supports reverse proxy addresses with path prefixes; URLs cannot embed usernames, passwords, query tokens or fragments. If the format is incorrect, a prompt will be displayed below the address box, and the original effective address remains unchanged.

Clicking "Test Connection" only checks the service reachability. It does not synthesize lines, switch weights, or prove that the backend is idle. The connection/request/composition timeout is set in the Advanced page and takes effect for all engines: connection range `1～120` seconds, request and compositing range `1～600` seconds; compositing default `180` seconds.

### Create a voice line

1. Click "Add" under "Voice".
2. Select the voice line to be edited in the drop-down box and fill in a name for easy identification. Changing the name does not change the character's reference to the voice line.
3. Select a service instance. When "Follow current instance" is selected, the instance selected by the switch above is used; explicitly selecting local or remote can fix the instance used by this sound line.
4. Fill in the GPT weight `.ckpt`, the SoVITS weight `.pth`, the reference audio, and the Chinese “reference lines” that correspond verbatim to the reference audio. Local instances can use "Browse" to select files.
5. Wait for "Saved" to appear at the bottom of the window. Newly created voices with incomplete resources will remain in the draft and cannot be regarded as successfully saved.
6. Enter text in "Audition" and click "Audio selected voice". Click "Stop Listening" when you need to interrupt.

Resources are only maintained in the currently selected voice. To modify the GPT resource of a certain character, first find the voice assigned to it, and then edit it here. There is no need to fill in a set of weights for each character repeatedly.

The relative resource path of the local voice is based on the directory where the character directory JSON is located. The weight of the remote sound line and the reference audio must already exist on the server, and fill in the path that the server can access; the client will not upload files, nor will it replace the server path with the local path of the same name.

### Use GPT voices for official dubbing

After creating a new voice line, you still need to complete the assignment:

1. Select GPT-SoVITS on the "Engine and Voices" page and click "Set as Default Engine".
2. Turn on "Enable Character Voice" on the "Character" page.
3. Explicitly select the newly created GPT voice in "Default NPC Voice" as the voice when the character is not matched.
4. Select the voices for travelers and known characters as needed, wait until "Saved" is displayed at the bottom of the window, and then close the settings window.

> Just creating a GPT voice, just setting it as the default engine, or turning off the character voice will not automatically set this voice as the default voice. Turning off a character's voice still uses the old default sound fields in the configuration; new configurations may not already have these resources. When configuring GPT for the first time, please turn on the character voice and explicitly specify the default NPC voice to avoid the error that the default resource is empty.

### Experimental streaming dubbing

Turn on "Per-sentence streaming synthesis and incremental playback (experimental, complete synthesis when turned off)" and it will take effect after closing the settings window. It is turned off by default and requires the backend to support the current `api_v2` sentence streaming protocol; other engines will not become streaming just by turning on this switch.

The current GPT protocol fixes Chinese text, Chinese reference language, `cut5` segmentation and WAV, and does not provide speech rate or other streaming modes not shown in the interface. The audition is always played after complete reception, and the audition cannot be used to prove that the official streaming playback is normal.

The complete mode will replace the old sentence after the new sentence audio is ready; the streaming mode will wait for the new sentence to have enough valid audio before taking over. This sentence may be stopped when there is a shortage of material or the flow is interrupted. The clips that have been broadcast cannot be withdrawn, and they will not be automatically resynthesized and spliced. When a problem occurs, turn off the streaming switch and use full mode to troubleshoot.

## Characters, Travelers and Default Voices

The voice line is the configuration of "how to synthesize the sound", and the role is the rule of "which voice line to use when recognizing whom". Multiple characters can share a voice line, or use voices from different engines in the same character catalog.

###Default rules

- When "Enable Character Voices" is turned off, all dialogue uses the default voice of the default engine.
- After opening, clear character assignments take precedence; when there is no dedicated voice available and you fall back according to the "When character voice cannot be found" setting, the clearly specified "default NPC voice" is used first. It can be a voice from another engine, not overridden by the default engine selection.
- The default configuration of the default engine is used when no default NPC voice is explicitly specified.
- "Not separately specified (use default rules)" in the drop-down box means that the voice line is not specified separately, which is not equal to the first item in the automatic selection list.

### Traveler

The nicknames that will appear in the "Traveler → In-Game Nickname" filling screen, if there are multiple historical nicknames, one per line; select the prepared voice line in "Voice Line".

The nickname is used for OCR matching and will not modify the in-game name. Do not fill in the existing names, aliases or identification errors of other roles, otherwise the directory verification will reject the conflict. In the character list, Kong and Ying can still have their own voices; selecting the voice of the traveler does not mean automatically determining the gender of all texts that mention "traveler".

### Known roles

Search for a name, alias, or identify bug above the character list. After selecting the role, you can edit:

| Field | Function |
| --- | --- |
| Formal name | Formal name on the screen, one per line, fill in at least one item |
| Aliases | Other names that may appear for the same character |
| Recognition error correction | Attribute the confirmed name misrecognition result to this character without modifying the dialogue text |
| Voice | Select from prepared voices; use default rules if not specified separately |
| Role ID | A unique identifier within the role directory. It is referenced by rules such as travelers and generally does not need to be changed |

Use "Add Role" to add and "Delete" to remove selected roles. When recognizing a name, the official name, alias and recognition correction will be tried in sequence, and roles will not be replaced at will just because the names are similar.

"Advanced → When character voice cannot be found" allows you to choose to use the default NPC voice or report an error, which is used when it is known that the character has no voice assigned or the voice resource is unavailable. Ordinary NPCs always use the default NPC voice line, which does not mean that the configuration is wrong; an available default NPC voice line should be prepared first.

### Narration

The "narration voice line" can be saved, but the current real-time dialogue link has not yet passed in the clear narration context, and the automatic narration routing has not yet been connected. You cannot rely on this to automatically switch dialogue without a name bar to the narration voice.

Name OCR failure does not equal narration either. When troubleshooting the sound of an unnamed screen, first check the actual hit sound line and the default NPC fallback. Do not judge the routing result just based on the empty name.

## Automatic saving and effective time

The settings use auto-save and there is no separate save button. Automatic dubbing pauses when the settings window is opened; when the window is closed, save the character catalog draft and then restart with new settings.

| Modify content | Writing method | When to use dubbing |
| --- | --- | --- |
| Default engine, sampling interval, connection, timeout and general parameters of each engine | Automatically saved by BetterGI, changes within a window of about 500 ms will be merged and written; the URL must pass the format check first | After closing the setting window; Use immediately for audition |
| Characters, traveler nicknames, default rules, voices and resources | Validate after input pause for 750 ms, only valid drafts will be automatically saved | After closing the settings window; audition using the selected engine or the current voice draft |

750 ms is the anti-shake time for arranging verification and saving, not the time limit for disk writing to be completed. Please refer to the saving status at the bottom of the window, such as "Saved · Valid after closing the setting window". Switching voices, engines, or tabs will not clear the input or cancel a scheduled save.

Existing valid files will not be directly overwritten in the following situations:

- Incomplete new voice name, voice ID, or reference.
- The newly imported native GPT weights or reference audio paths do not exist.
- The character directory file was modified by another program and the current draft version has expired.
- The character directory file path was changed during editing, and the current draft still belongs to the old target.

Old assets that have been saved but are temporarily unavailable can be retained and diagnostics displayed, without silently changing to the first voice line. When input is continued during the save period, newer input will be scheduled to be saved again.

If the draft of the role directory cannot be saved when closing the settings window, the card will prompt "There are unsaved modifications to the role directory" and the draft will be retained. You can continue to make corrections by opening the settings window again. Closing the settings window does not discard the draft.

When closing the main window normally or exiting from the tray, the program will try to empty the role directory draft; failure to verify or save the draft will prevent the exit and prompt for correction. Closing to the tray only hides the window and does not mean exiting. Invalid URLs are only retained in the editing input, and the original valid addresses are still retained. Exiting is not guaranteed to be prevented; please correct it before closing. Forced end of the process, forced system shutdown or power outage does not guarantee that unfinished input will be saved.

While the audition is in progress, protected character and resource editing operations will be temporarily disabled and will be restored after the audition ends.

## Role directory files, imports and backups

"Advanced → Character Directory File" determines the currently used character and voice list. The default is `User/QuestVoice/routing.json` in the program directory. The "directory" here refers to the JSON list, not the game directory or model folder.

When you open the settings window for the first time, samples will be prepared on demand; the samples do not have dubbing weights, which does not mean that the characters in them have their own voices. Existing configuration will not be overwritten by the example.

Actions below the path:

| Operation | Behavior |
| --- | --- |
| Reload | Read the list from the current file; if there are unsaved modifications, confirm whether to abandon |
| Verification | Checking the current draft structure, engine and references does not mean checking that the service is reachable or the synthesis is actually completed |
| Import... | Read the selected JSON, after confirming the prompt, automatically save the valid content to the current file and keep the backup |
| Export... | Write the verified draft to another JSON, without replacing the automatic saving of the current file |
| Create a new empty directory | When the current target file does not exist, create an empty draft list; the valid content is still processed according to the automatic saving mechanism |

> The import will arrange to write the current character directory file, not just preview. Check the current path first, and then confirm the import; back up the existing configuration first if you need to retain it. You cannot select the target as the current file when exporting.

A successful save will retain a `.bak` backup of the original file, for example `routing.json.bak`. This is a backup of old files at the time of save and does not replace the user's own long-term backup.

When the "File Conflict" appears at the bottom of the window, do not continue to overwrite the new configuration on disk with the old draft. First export the draft that can pass the verification, then reload and check the differences. When preparing to switch the character directory file path, you should also process the old draft first; the program will not automatically write the old input to the new destination.

The old version v1 list can continue to be read, edited and successfully saved or exported and written as v2. Simply loading will not upgrade. The old v1 list continues to use fixed sounds under the normal engine; when you need to assign voices by role, complete effective editing first and save it as v2.

## Stop and exception recovery

Turn off the card switch to stop dubbing. Requests that have been sent to GPT-SoVITS may still need to be drained, during which the card displays "Stop"; canceling local playback does not mean that remote inference has ended. These requests are aborted directly when the application exits.

If "Backend status unknown" appears after the connection is interrupted, restore in the following order:

1. Turn off the card switch and wait for the stop to complete.
2. Manually restore or restart the GPT-SoVITS service to confirm that it is available.
3. Click "Confirm backend has been restarted" in the card status line.
4. Turn on the card switch and the automatic dubbing will start again.

"Confirm backend has been restarted" is only displayed when the backend status is unknown and cannot be clicked while it is running. The program will not close or restart the external GPT service for you; exiting BetterGI will only close the local work.

## FAQ

| Phenomenon | Recommended inspection |
| --- | --- |
| There is no "Automatic Dubbing" card on the real-time trigger page | Confirm that the current version indeed contains this function, and do not apply the interface instructions of other branches to the current installation package |
| The switch is turned on, and the card shows "Waiting to start the screenshot maker" | Bind Genshin Impact on the startup page and start taking screenshots |
| The card displays "Independent tasks are running and have been paused" | Dubbing will be paused when tasks such as One-stop and JS scripts are running and will be automatically resumed after the task is completed |
| The audition is normal, but it is not recognized after entering the game | The audition does not rely on OCR and game screenshots; check whether the screenshot is started, whether the game is in the foreground, whether the dialogue is displayed for long enough, and whether it is in the pause hotkey, battle or teleportation |
| Prompt that global OCR initialization or recognition failed | Check the "OCR Configuration" "Hardware Acceleration" settings and logs; you can first turn on "OCR Use CPU" to eliminate graphics card or driver problems. Other functions that use OCR often also fail at the same time |
| The dialogue interface can be detected, but the name or lines are often not recognized | Check whether the "PaddleOCR model" is consistent with the game language; you can try Simplified Chinese `V6` |
| Recognition is slow and cannot keep up with the dialogue | Turn off "OCR uses CPU" and use the graphics card instead, or increase the sampling interval appropriately |
| The GPT voice can be auditioned, but the official dubbing prompts that the default resource is empty | Check whether "Enable character voice" is turned on, and whether the default NPC explicitly selects the established GPT voice |
| Changing the engine but still using the original sound | Check whether the ★ of the default engine has been changed to the new engine; the voices assigned to the characters are played according to their respective engines |
| The character does not use an exclusive voice | Check the settings of "Enable character voice", recognized name, official name/alias/recognition correction, voice assignment, "When character voice not found", and whether the modification has been saved |
| The unnamed screen does not use the narration voice line | The current real-time pipeline has not yet connected to the automatic narration routing; check the default NPC fallback and actual routing results first |
| The bottom of the window always displays "Waiting for valid configuration input" | Check all unfinished voices, names, voice IDs, references and newly filled local paths. Do not take a pause of 750 ms as a necessary save success |
| Prompt file conflicts or path changes | Export a valid draft, reload the corresponding file and check; do not directly overwrite other people's modifications |
| The URL input was not saved | Use the full HTTP/HTTPS address, keep the sub-path required by the service, and do not include account numbers, passwords, query tokens or fragments in the URL |
| TLS, timeout, authentication or throttling errors occurred in the online engine | Check the network, service address and credentials; connection detection does not mean synthesis success. Do not deal with it by turning off certificate verification. You can first switch to the local system voice to eliminate network factors |
| The screen has changed sentences, but the previous sentence can still be heard | The new sentences will take over after the audio is ready, and the old sentences may continue to play; turn off the switch when you need to stop immediately |
| Some controls in the settings window cannot be edited | They will be temporarily disabled when the audition is in progress, wait until the audition ends or click "Stop Audition" |

## Configuration file

The following paths are relative to the BetterGI program directory; when the character directory file path is modified, the actual settings shall prevail.

| path | content |
| --- | --- |
| `User/config.json` | Switch, default engine, sampling interval, connection, timeout and each engine parameters; may include private information such as local path, API Key and so on |
| `User/QuestVoice/routing.json` | Characters, nicknames, default rules and voices; may reference local or server weights and reference audio |
| `User/QuestVoice/routing.json.bak` | The backup of the old content of the role directory also needs to be processed according to private configuration |
| `User/QuestVoice/auto-scene.json` | Dialogue scene resources deployed on demand, please do not change them at will if you are not familiar with the format |
| `User/QuestVoice/cache/` | Temporary audio for each round of dubbing, cleaned up after normal stop; abnormal exit may leave files behind |
| `log/` | BetterGI main log, which may include dialogue, recognition results, resource paths and error messages |

The Key is displayed as a mask in the interface, which does not mean that the configuration file has been encrypted. Do not directly upload the entire `User` directory, backups, reference recordings or logs; desensitize them before reporting issues. When using an online engine, the text to be synthesized will be sent to the corresponding service; when using models, character voices, or services provided by others, the corresponding conditions of use should be followed.

## Feedback question

When giving feedback, it is recommended to provide: BetterGI version, game version, resolution, window mode, DPI, screenshot method, PaddleOCR model, hardware acceleration settings and whether "OCR uses CPU" is turned on, the engine used and local/remote mode, whether character voice or streaming is enabled, and the specific steps to trigger the problem.

Attach the relevant status and desensitization logs in the card, and indicate whether the problem occurs in the audition, configuration saving, dialogue recognition, role matching, synthesis or playback stages.

The implementation entrances are located at `GameTask/QuestVoice`, `Service/QuestVoiceService*.cs`, `View/Pages/QuestVoiceCard.xaml` and `View/Windows/QuestVoiceSettingsWindow.xaml`.
