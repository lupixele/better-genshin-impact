// BetterGI floating window: Bilibili site adaptation (see Docs/design/guide-window.md section 7.3).
// Only the adaptation object is registered, called by guide-bridge.js. The selector and page structure are based on the 2026-10 B site page. You only need to change this file when revising.
// If any adaptation fails, null/false will be returned, and the playback bridge will fall back to general control without affecting the page itself.
(() => {
    'use strict';
    if (window.top !== window) {
        return;
    }

    const sites = window.__bgiGuideSites = window.__bgiGuideSites || [];

    /** Query a single element */
    const q = (selector, root) => (root || document).querySelector(selector);
    /** Query element list */
    const qa = (selector, root) => Array.from((root || document).querySelectorAll(selector));

    /** Initial data of the page; after jumping within the page, it may still be the data of the previous video. Please check with the URL before use. */
    const initialState = () => {
        try {
            return window.__INITIAL_STATE__ || null;
        } catch (_) {
            return null;
        }
    };

    /** Parse BV, AV, drama number and score from URL P */
    const parseUrl = () => {
        const url = new URL(location.href);
        const bv = /\/video\/(BV[0-9A-Za-z]{10})/.exec(url.pathname);
        const av = /\/video\/av(\d+)/i.exec(url.pathname);
        const bangumi = /\/bangumi\/play\/(ep|ss)(\d+)/i.exec(url.pathname);
        const p = parseInt(url.searchParams.get('p') || '1', 10);
        return {
            bv: bv ? bv[1] : null,
            av: av ? av[1] : null,
            bangumiType: bangumi ? bangumi[1].toLowerCase() : null,
            bangumiId: bangumi ? bangumi[2] : null,
            p: Number.isFinite(p) && p > 0 ? p : 1,
        };
    };

    /** Data of the current video (when consistent with the BV number in the URL) */
    const videoData = (u) => {
        const s = initialState();
        const data = s && s.videoData;
        if (!data || !u.bv || data.bvid !== u.bv) {
            return null;
        }
        return data;
    };

    /** Remove site suffix from title */
    const cleanTitle = (title) => (title || '')
        .replace(/_哔哩哔哩_bilibili$/, '')
        .replace(/_bilibili$/i, '')
        .replace(/-哔哩哔哩.*$/, '')
        .trim();

    /** Video logo and title */
    const info = () => {
        const u = parseUrl();
        let key = null;
        if (u.bv) {
            key = `bilibili:${u.bv}:p${u.p}`;
        } else if (u.av) {
            key = `bilibili:av${u.av}:p${u.p}`;
        } else if (u.bangumiType) {
            key = `bilibili:${u.bangumiType}${u.bangumiId}`;
        }

        const data = videoData(u);
        let title = data && data.title ? data.title : cleanTitle(document.title);
        if (data && Array.isArray(data.pages) && data.pages.length > 1) {
            const page = data.pages[u.p - 1];
            if (page && page.part) {
                title = `${title} · ${page.part}`;
            }
        }
        return { videoKey: key, title };
    };

    /** The current item in the collection list: match the BV number first by data-key */
    const podItems = () => qa('.video-pod__list .video-pod__item');
    const activePodIndex = (items, bv) => {
        let index = items.findIndex((item) => bv && item.getAttribute('data-key') === bv);
        if (index < 0) {
            index = items.findIndex((item) => item.classList.contains('active'));
        }
        return index;
    };

    /** Episode information: P, collection, drama */
    const episode = () => {
        const u = parseUrl();
        const data = videoData(u);
        if (data && Array.isArray(data.pages) && data.pages.length > 1) {
            return { kind: 'pages', index: u.p, count: data.pages.length, hasPrev: u.p > 1, hasNext: u.p < data.pages.length };
        }

        const items = podItems();
        if (items.length > 1) {
            const index = activePodIndex(items, u.bv);
            if (index >= 0) {
                return { kind: 'pod', index: index + 1, count: items.length, hasPrev: index > 0, hasNext: index < items.length - 1 };
            }
        }

        const next = q('.bpx-player-ctrl-next');
        if (next) {
            return { kind: 'player', index: 0, count: 0, hasPrev: false, hasNext: true };
        }
        return null;
    };

    /** Switch to an adjacent episode without looping from beginning to end */
    const switchEpisode = (offset) => {
        const u = parseUrl();
        const ep = episode();
        const missing = { ok: false, reason: offset > 0 ? 'noNext' : 'noPrev' };
        if (!ep) {
            return missing;
        }

        if (ep.kind === 'pages') {
            const target = ep.index + offset;
            if (target < 1 || target > ep.count) {
                return missing;
            }
            // Set adjacent p parameters for normal navigation, retain other parameters, and remove old time positioning
            const url = new URL(location.href);
            url.searchParams.set('p', String(target));
            url.searchParams.delete('t');
            location.href = url.toString();
            return { ok: true };
        }

        if (ep.kind === 'pod') {
            const items = podItems();
            const index = activePodIndex(items, u.bv);
            const target = items[index + offset];
            if (!target) {
                return missing;
            }
            const key = target.getAttribute('data-key');
            if (key && /^BV[0-9A-Za-z]{10}$/.test(key)) {
                location.href = new URL(`/video/${key}/`, location.origin).toString();
                return { ok: true };
            }
            const clickable = q('.title, .simple-base-item, a', target) || target;
            clickable.click();
            return { ok: true };
        }

        if (offset > 0) {
            const next = q('.bpx-player-ctrl-next');
            if (next) {
                next.click();
                return { ok: true };
            }
        }
        return missing;
    };

    /** player container */
    const container = () => q('.bpx-player-container');

    /** Whether the webpage is in full screen or full screen; returns null if the player has not loaded yet */
    const isImmersive = () => {
        const c = container();
        if (!c) {
            return null;
        }
        const mode = c.getAttribute('data-screen');
        return mode === 'web' || mode === 'full';
    };

    /** Enter or exit full-screen webpage; return false when the player has not been loaded, and the playback bridge will try again later. */
    const setImmersive = (on) => {
        const button = q('.bpx-player-ctrl-web');
        const current = isImmersive();
        if (!button || current === null) {
            return false;
        }
        if (current !== on) {
            button.click();
        }
        return true;
    };

    /** Player subtitle layer text; returns null if there is no subtitle layer, and the HTML5 subtitle track is read by the playback bridge */
    const readSubtitle = () => {
        let nodes = qa('.bili-subtitle-x-subtitle-panel-text');
        if (!nodes.length) {
            nodes = qa('.bpx-player-subtitle-panel-text');
        }
        if (!nodes.length) {
            return container() ? '' : null;
        }
        return nodes.map((node) => (node.textContent || '').trim()).filter((text) => text).join('\n');
    };

    /** Hide the subtitles in the player when the subtitle floating window is turned on: only the visibility is changed, the text can still be read */
    const subtitleHideCss = '.bili-subtitle-x-subtitle-panel, .bpx-player-subtitle-panel-wrap, .bpx-player-subtitle-wrap { opacity: 0 !important; }';

    /** Videos that automatically turn on subtitles have been processed. In this episode, the user manually turned them off or changed the language and no longer intervened. */
    let subtitleHandledKey = null;
    let subtitleTimer = 0;

    /** Automatically turn on Chinese subtitles: Normal Chinese first, followed by AI Chinese; wait for about 30 seconds at most */
    const enableChineseSubtitle = () => {
        const key = info().videoKey;
        if (!key || subtitleHandledKey === key) {
            return;
        }
        subtitleHandledKey = key;
        if (subtitleTimer) {
            clearInterval(subtitleTimer);
        }

        let tries = 0;
        subtitleTimer = setInterval(() => {
            tries++;
            if (tries > 30 || info().videoKey !== key) {
                clearInterval(subtitleTimer);
                subtitleTimer = 0;
                return;
            }

            const items = qa('.bpx-player-ctrl-subtitle-language-item');
            if (!items.length) {
                return;
            }

            const lan = (item) => (item.getAttribute('data-lan') || '').toLowerCase();
            const pick = items.find((item) => /^zh/.test(lan(item)))
                || items.find((item) => /^ai-zh/.test(lan(item)))
                || items.find((item) => /中文/.test(item.textContent || ''));
            clearInterval(subtitleTimer);
            subtitleTimer = 0;
            if (pick && !pick.classList.contains('bpx-state-active')) {
                pick.click();
            }
        }, 1000);
    };

    /** Checkbox for barrage switch */
    const danmakuInput = () => q('.bui-danmaku-switch-input') || q('.bpx-player-dm-switch input');

    /** Whether the barrage is turned on; returns null if there is no switch */
    const getDanmaku = () => {
        const input = danmakuInput();
        return input ? !!input.checked : null;
    };

    /** Switch barrage */
    const setDanmaku = (on) => {
        const input = danmakuInput();
        if (!input) {
            return null;
        }
        if (!!input.checked !== on) {
            input.click();
        }
        return on;
    };

    /** Video element in the player (some videos use bwp-video custom element) */
    const findVideo = () => q('.bpx-player-video-wrap video, .bpx-player-video-wrap bwp-video');

    sites.push({
        name: 'bilibili',
        match: (loc) => /(^|\.)bilibili\.com$/i.test(loc.hostname),
        info,
        episode,
        switchEpisode,
        isImmersive,
        setImmersive,
        readSubtitle,
        subtitleHideCss,
        enableChineseSubtitle,
        getDanmaku,
        setDanmaku,
        findVideo,
    });
})();
