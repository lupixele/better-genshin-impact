# Design Document / ADR

This directory stores design documents and architecture decision records (Architecture Decision Record).

A record of each ADR recommendation: background, alternatives, decision outcomes, and reasons for the decision.

## Document list

- [Pulonia mission system architecture overview](pulonia/README.md) (See [pulonia/roadmap.md](pulonia/roadmap.md) for roadmap and acceptance status; the old entrance [automation-system.md](automation-system.md) remains as a jump page)
- [Capability boundaries and IPC planning of three instances](instance-capability-boundaries.md) (Current status check and follow-up planning)
- [Instance, account, configuration and route CD overall design](instance-account-model.md) (Version 3, the direction has been confirmed; the 7 steps in Section 13 have been implemented on 2026-11-01, pending user acceptance; the account is classified into Pulonia, the user sets the current account of the instance, strictly checks the UID when switching, and only compares the prompts when following the current account; the ledger is changed to the completion record stored by the account; each instance coordinates its own operation, and the main instance is released in one step; the trigger is triggered according to the execution instance)
- [BetterGI Multi-Instance Named Pipe Protocol](multi-instance-ipc.md)
- [BetterGI input layer InputHub design](input-hub.md)
- [Keyboard and mouse monitoring support key combinations, hotkey input control transformation] (input-monitor-hotkey.md) (Version 1, to be confirmed; global hooks restored to `GlobalInputMonitor`, hotkeys restored to `HotkeyService`, keyboard and mouse monitoring support key combinations, hotkey input control transformation)
- [MaskWindow unified design](mask-window.md)
- [Minimap layered SIFT and regional classification positioning design](minimap-layered-sift.md) (Version 1, the main program has been implemented, pending in-game acceptance)
- [Configuration persistence link (AllConfig save) optimization](config-persistence.md)
- [Real-time trigger life cycle and start-stop design](realtime-trigger.md)
- [TaskTriggerDispatcher Dependency Injection Transformation Design](task-trigger-dispatcher-di.md)
- [Remove TaskContext: pass GameRuntime explicitly by lifecycle](task-context-removal.md)
- [BetterGI external access service design](external-access.md)
- [Independent task contract reconstruction: ISoloTask generic](task-contract.md) (Core migration completed, unified session lease to be implemented; verified on 2026-10-24)
- [Unification of automatic combat strategies: strategy model, keyboard and mouse recording implementation and strategy selection control] (auto-fight-strategy.md) (version 3, confirmed)
- [Unified resin usage settings: pop-up interface, parameter contract and task adaptation] (resin-usage-settings.md) (Version 3, implemented, pending interface and in-game acceptance)
- [Infrastructure unification: WebView2, network and download, cache, temporary files] (infrastructure-foundation.md) (Version 2, confirmed, pending implementation)
- [JS script custom HTML settings page](js-script-html-settings.md) (version 3, has been implemented in the `feat/js-html-settings` branch, pending interface acceptance)
- [Suspended Window (Strategy Window)](guide-window.md) (Version 2, confirmed, under implementation; first version code has been completed, pending in-game verification)
- [Automatic Dubbing Optimization](questvoice-simplification.md) (Version 4, implemented, pending in-game acceptance; the entrance is integrated into the real-time trigger page, and OCR directly uses the global OCR and its configuration)
- [Plug-in system and OCR model plug-in](plugin-system.md) (Version 2, partially implemented; the pluggable mechanism, plug-in host, plug-in page, and plug-in setting interface have been implemented, the main program only retains PP-OCRv6, and other models are in the `bettergi-plugins` warehouse as 6 plug-ins; the transfer task extraction interface `ITpTask`, created by pluggable capability `ITpTaskFactory`, PR #3697 A complete implementation of experimental transmission is provided as a plug-in; pending interface and in-game acceptance)
- [Plug-in page revision and plug-in store](plugin-store.md) (Version 3, implemented, the index and CI of the plug-in warehouse are in bettergi-plugins; the plug-in has an icon and cover, is displayed in a card grid, and is divided into two labels: "Installed" and "Store", and the function selection is placed on the plug-in details page; the store is pulled from the JSON index, built-in CNB, GitHub two official sources and supports custom sources, the installation package can be from Release or NuGet; replaces the NuGet browsing and checking updates that are not implemented in plugin-system.md)
- [Interface language plug-in](ui-language-plugin.md) (Version 1, implemented, pending interface acceptance; plug-in uses assembly feature `[assembly: UiLanguage]` to declare interface language and can override built-in language, Italian language is migrated to `lang_it` plug-in in `bettergi-plugins`)
- [Key macro: Keyboard and mouse macro that cannot read images](key-macro.md) (Version 2, confirmed, first phase of implementation, 2026-10-31; each macro is saved as a txt under `User/BgiMacro`, individually bound shortcut keys, supports single, press and hold cycle, switch cycle; only basic keyboard and mouse commands and wait, parsing and execution are independent of combat strategy; provides step view and script view with highlighting, completion, and real-time verification)
- [Game text multi-language (GameText) transformation design](game-text-i18n.md)
