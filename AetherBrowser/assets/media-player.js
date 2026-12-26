/* =====================================================================
   AETHER BROWSER — Futuristic YouTube-Style HTML5 Video Player Overlay
   Injected safely via WebView2 with Shadow DOM isolation.
   ===================================================================== */
(function () {
  'use strict';

  if (window.__aetherMediaPlayerLoaded) return;
  window.__aetherMediaPlayerLoaded = true;

  const HOST = (location.hostname || '').toLowerCase();
  // Do not replace established full-featured custom video players
  const SKIP_HOSTS = [
    'aether.local',
    'youtube.com',
    'youtu.be',
    'netflix.com',
    'twitch.tv',
    'vimeo.com',
    'disneyplus.com',
    'max.com',
    'hbomax.com',
    'primevideo.com',
    'open.spotify.com',
    'tiktok.com',
    'instagram.com',
    'facebook.com',
    'x.com',
    'twitter.com',
    'reddit.com',
    'dailymotion.com'
  ];

  const isSkippedHost = SKIP_HOSTS.some((h) => HOST === h || HOST.endsWith('.' + h));
  if (isSkippedHost) return;

  const VIDEO_EXT_RE = /\.(mp4|webm|mov|m4v|ogv|ogg|mkv)(\?|#|$)/i;

  function isStandaloneVideoPage() {
    if ((document.contentType || '').toLowerCase().startsWith('video/')) return true;
    if (VIDEO_EXT_RE.test(location.pathname || '') && document.body) {
      const vids = document.body.querySelectorAll('video');
      if (vids.length === 1 && document.body.children.length <= 3) return true;
    }
    return false;
  }

  function formatTime(sec) {
    if (!isFinite(sec) || sec < 0) return '0:00';
    sec = Math.floor(sec);
    const h = Math.floor(sec / 3600);
    const m = Math.floor((sec % 3600) / 60);
    const s = sec % 60;
    const pad = (n) => (n < 10 ? '0' + n : '' + n);
    return h > 0 ? `${h}:${pad(m)}:${pad(s)}` : `${m}:${pad(s)}`;
  }

  function triggerDownload(url) {
    if (!url) return;
    const isHttp = /^https?:\/\//i.test(url);
    if (isHttp && window.chrome && window.chrome.webview) {
      try {
        window.chrome.webview.postMessage(JSON.stringify({ type: 'downloadMedia', value: url }));
        return;
      } catch {}
    }
    try {
      const a = document.createElement('a');
      a.href = url;
      const cleanName = (url.split('/').pop() || 'video.mp4').split('?')[0].split('#')[0] || 'video.mp4';
      a.download = cleanName;
      document.body.appendChild(a);
      a.click();
      a.remove();
    } catch {}
  }

  const STYLES = `
    :host {
      all: initial;
      position: absolute;
      inset: 0;
      z-index: 2147483000;
      pointer-events: none;
      font-family: "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif;
      color: #eef2ff;
      user-select: none;
    }
    * { box-sizing: border-box; }
    .layer {
      position: absolute;
      inset: 0;
      display: flex;
      flex-direction: column;
      justify-content: flex-end;
      pointer-events: none;
    }
    .click-surface {
      position: absolute;
      inset: 0;
      pointer-events: auto;
      cursor: pointer;
    }
    .layer.idle .click-surface { cursor: none; }
    .center-pulse {
      position: absolute;
      top: 50%;
      left: 50%;
      width: 68px;
      height: 68px;
      margin: -34px 0 0 -34px;
      border-radius: 50%;
      background: rgba(8, 12, 24, 0.72);
      border: 1px solid rgba(0, 229, 255, 0.45);
      box-shadow: 0 0 28px rgba(0, 229, 255, 0.25);
      display: flex;
      align-items: center;
      justify-content: center;
      opacity: 0;
      transform: scale(0.8);
      transition: opacity 0.22s ease, transform 0.22s ease;
      pointer-events: none;
    }
    .center-pulse.show {
      opacity: 1;
      transform: scale(1);
    }
    .center-pulse svg { width: 30px; height: 30px; fill: #00e5ff; }
    .top-bar {
      position: absolute;
      top: 0; left: 0; right: 0;
      padding: 14px 18px 28px;
      background: linear-gradient(180deg, rgba(6, 9, 17, 0.85) 0%, transparent 100%);
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      opacity: 1;
      transition: opacity 0.25s ease;
      pointer-events: none;
    }
    .layer.playing.idle .top-bar { opacity: 0; }
    .title-pill {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      max-width: 72%;
      padding: 5px 12px;
      border-radius: 999px;
      background: rgba(10, 14, 24, 0.65);
      border: 1px solid rgba(148, 175, 255, 0.16);
      backdrop-filter: blur(10px);
      font-size: 12.5px;
      font-weight: 500;
      color: #eef2ff;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .title-dot {
      width: 7px; height: 7px; border-radius: 50%;
      background: #00e5ff; box-shadow: 0 0 8px #00e5ff; flex-shrink: 0;
    }
    .controls {
      position: relative;
      z-index: 2;
      padding: 36px 14px 10px;
      background: linear-gradient(0deg, rgba(6, 9, 17, 0.94) 0%, rgba(6, 9, 17, 0.62) 60%, transparent 100%);
      pointer-events: auto;
      opacity: 1;
      transition: opacity 0.25s ease, transform 0.25s ease;
    }
    .layer.playing.idle .controls {
      opacity: 0;
      transform: translateY(6px);
      pointer-events: none;
    }
    .progress-wrap {
      position: relative;
      height: 18px;
      display: flex;
      align-items: center;
      cursor: pointer;
      margin-bottom: 4px;
    }
    .progress-track {
      position: relative;
      width: 100%;
      height: 4px;
      border-radius: 99px;
      background: rgba(255, 255, 255, 0.2);
      transition: height 0.14s ease;
    }
    .progress-wrap:hover .progress-track { height: 6px; }
    .progress-buffered {
      position: absolute;
      top: 0; bottom: 0; left: 0;
      border-radius: 99px;
      background: rgba(186, 206, 255, 0.35);
      width: 0%;
    }
    .progress-played {
      position: absolute;
      top: 0; bottom: 0; left: 0;
      border-radius: 99px;
      background: linear-gradient(90deg, #00e5ff, #7c5cff);
      box-shadow: 0 0 10px rgba(0, 229, 255, 0.6);
      width: 0%;
    }
    .progress-thumb {
      position: absolute;
      top: 50%;
      left: 0%;
      width: 13px;
      height: 13px;
      border-radius: 50%;
      background: #00e5ff;
      border: 2px solid #ffffff;
      box-shadow: 0 0 10px rgba(0, 229, 255, 0.85);
      transform: translate(-50%, -50%) scale(0);
      transition: transform 0.14s ease;
    }
    .progress-wrap:hover .progress-thumb,
    .progress-wrap.dragging .progress-thumb {
      transform: translate(-50%, -50%) scale(1);
    }
    .time-tooltip {
      position: absolute;
      bottom: 20px;
      transform: translateX(-50%);
      padding: 3px 7px;
      border-radius: 6px;
      background: rgba(8, 12, 24, 0.92);
      border: 1px solid rgba(0, 229, 255, 0.35);
      font-size: 11px;
      font-variant-numeric: tabular-nums;
      color: #eef2ff;
      pointer-events: none;
      opacity: 0;
      transition: opacity 0.12s ease;
      white-space: nowrap;
    }
    .progress-wrap:hover .time-tooltip { opacity: 1; }
    .row {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      height: 36px;
    }
    .group {
      display: flex;
      align-items: center;
      gap: 4px;
    }
    button.ctrl {
      width: 34px;
      height: 34px;
      border-radius: 9px;
      border: none;
      background: transparent;
      color: #eef2ff;
      display: flex;
      align-items: center;
      justify-content: center;
      cursor: pointer;
      transition: background 0.14s ease, color 0.14s ease, transform 0.1s ease;
    }
    button.ctrl:hover {
      background: rgba(0, 229, 255, 0.14);
      color: #00e5ff;
    }
    button.ctrl:active { transform: scale(0.92); }
    button.ctrl.active {
      color: #00e5ff;
      background: rgba(0, 229, 255, 0.14);
    }
    button.ctrl.disabled {
      opacity: 0.35;
      cursor: default;
    }
    button.ctrl svg { width: 19px; height: 19px; fill: currentColor; }
    button.ctrl svg.stroke { fill: none; stroke: currentColor; stroke-width: 1.85; stroke-linecap: round; stroke-linejoin: round; }
    .vol-wrap {
      display: flex;
      align-items: center;
      gap: 2px;
    }
    .vol-slider {
      width: 0;
      opacity: 0;
      margin: 0;
      accent-color: #00e5ff;
      cursor: pointer;
      transition: width 0.18s ease, opacity 0.18s ease, margin 0.18s ease;
    }
    .vol-wrap:hover .vol-slider,
    .vol-slider:focus {
      width: 72px;
      opacity: 1;
      margin-right: 6px;
    }
    .time-text {
      font-size: 12px;
      font-variant-numeric: tabular-nums;
      color: #cfd9f2;
      margin-left: 6px;
      white-space: nowrap;
    }
    .time-text span { color: #7e8db0; }
    .menu-anchor { position: relative; }
    .popup-menu {
      position: absolute;
      bottom: 44px;
      right: 0;
      min-width: 210px;
      padding: 6px;
      border-radius: 13px;
      background: rgba(11, 16, 30, 0.96);
      border: 1px solid rgba(148, 175, 255, 0.25);
      box-shadow: 0 18px 44px rgba(0, 0, 0, 0.65), 0 0 22px rgba(0, 229, 255, 0.12);
      backdrop-filter: blur(20px);
      display: none;
      flex-direction: column;
      gap: 2px;
      z-index: 5;
    }
    .popup-menu.open { display: flex; }
    .menu-title {
      font-size: 10px;
      font-weight: 600;
      letter-spacing: 0.08em;
      text-transform: uppercase;
      color: #7c8cb2;
      padding: 6px 10px 4px;
    }
    .menu-item {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      width: 100%;
      padding: 7px 10px;
      border-radius: 8px;
      border: none;
      background: transparent;
      color: #e6ecff;
      font-size: 12.2px;
      font-family: inherit;
      cursor: pointer;
      text-align: left;
    }
    .menu-item:hover { background: rgba(0, 229, 255, 0.14); color: #fff; }
    .menu-item .val { color: #00e5ff; font-size: 11.5px; font-weight: 600; }
    .menu-sep { height: 1px; background: rgba(148, 175, 255, 0.14); margin: 4px 2px; }
    .speed-pills {
      display: grid;
      grid-template-columns: repeat(3, 1fr);
      gap: 4px;
      padding: 2px 6px 6px;
    }
    .speed-pill {
      padding: 5px 0;
      border-radius: 7px;
      border: 1px solid rgba(148, 175, 255, 0.14);
      background: rgba(255, 255, 255, 0.04);
      color: #cfd9f2;
      font-size: 11.5px;
      cursor: pointer;
      font-family: inherit;
    }
    .speed-pill:hover { background: rgba(0, 229, 255, 0.14); color: #fff; }
    .speed-pill.active {
      background: linear-gradient(135deg, #00e5ff, #7c5cff);
      color: #060911;
      border-color: transparent;
      font-weight: 700;
    }
    .toast {
      position: absolute;
      top: 56px;
      left: 50%;
      transform: translateX(-50%);
      padding: 5px 14px;
      border-radius: 999px;
      background: rgba(10, 14, 24, 0.9);
      border: 1px solid rgba(0, 229, 255, 0.4);
      font-size: 12px;
      color: #eef2ff;
      opacity: 0;
      pointer-events: none;
      transition: opacity 0.2s ease;
    }
    .toast.show { opacity: 1; }
  `;

  function applyTheaterMode(video) {
    document.documentElement.style.background = '#060911';
    document.body.style.margin = '0';
    document.body.style.padding = '0';
    document.body.style.background = '#060911';
    document.body.style.overflow = 'hidden';
    document.body.style.display = 'flex';
    document.body.style.alignItems = 'center';
    document.body.style.justifyContent = 'center';
    document.body.style.width = '100vw';
    document.body.style.height = '100vh';

    video.style.width = '100%';
    video.style.height = '100%';
    video.style.maxWidth = '100vw';
    video.style.maxHeight = '100vh';
    video.style.objectFit = 'contain';
    video.style.background = '#000';
    video.style.outline = 'none';
  }

  function enhanceVideo(video, isTheater) {
    if (!video || video.dataset.aetherEnhanced === '1') return;
    if (video.dataset.aetherDisabled === '1') return;
    // Skip tiny ambient/background loops without controls
    if (!isTheater && !video.hasAttribute('controls')) return;

    video.dataset.aetherEnhanced = '1';
    video.controls = false;

    const parent = video.parentElement;
    if (!parent) return;

    const wrapper = document.createElement('div');
    wrapper.className = 'aether-video-wrap';
    wrapper.style.position = 'relative';
    wrapper.style.display = isTheater ? 'flex' : 'inline-block';
    wrapper.style.alignItems = 'center';
    wrapper.style.justifyContent = 'center';
    wrapper.style.background = '#000';
    wrapper.style.overflow = 'hidden';
    if (isTheater) {
      wrapper.style.width = '100vw';
      wrapper.style.height = '100vh';
    } else {
      const cs = getComputedStyle(video);
      wrapper.style.width = video.style.width || (cs.width !== '0px' ? cs.width : '100%');
      wrapper.style.height = video.style.height || (cs.height !== '0px' ? cs.height : 'auto');
      wrapper.style.maxWidth = '100%';
      wrapper.style.borderRadius = '12px';
    }

    parent.insertBefore(wrapper, video);
    wrapper.appendChild(video);

    if (isTheater) {
      applyTheaterMode(video);
    } else {
      video.style.width = '100%';
      video.style.height = '100%';
      video.style.display = 'block';
    }

    const host = document.createElement('div');
    const shadow = host.attachShadow({ mode: 'open' });
    wrapper.appendChild(host);

    const videoTitle = (() => {
      try {
        const u = video.currentSrc || video.src || location.href;
        const name = decodeURIComponent((u.split('/').pop() || '').split('?')[0].split('#')[0]);
        return name || document.title || 'Aether Video';
      } catch {
        return document.title || 'Aether Video';
      }
    })();

    shadow.innerHTML = `
      <style>${STYLES}</style>
      <div class="layer" id="layer">
        <div class="click-surface" id="surface"></div>
        <div class="toast" id="toast"></div>
        <div class="center-pulse" id="pulse">
          <svg viewBox="0 0 24 24" id="pulseIcon"><path d="M8 5v14l11-7z"/></svg>
        </div>

        <div class="top-bar">
          <div class="title-pill" title="${videoTitle.replace(/"/g, '&quot;')}">
            <span class="title-dot"></span>
            <span id="titleText">${videoTitle.replace(/</g, '&lt;')}</span>
          </div>
        </div>

        <div class="controls" id="controls">
          <div class="progress-wrap" id="progressWrap">
            <div class="time-tooltip" id="timeTip">0:00</div>
            <div class="progress-track">
              <div class="progress-buffered" id="buffered"></div>
              <div class="progress-played" id="played"></div>
              <div class="progress-thumb" id="thumb"></div>
            </div>
          </div>

          <div class="row">
            <div class="group">
              <button class="ctrl" id="btnPlay" title="Přehrát / Pozastavit (Mezerník)">
                <svg viewBox="0 0 24 24" id="playIcon"><path d="M8 5v14l11-7z"/></svg>
              </button>
              <button class="ctrl" id="btnBack10" title="Zpět o 10 s (J)">
                <svg class="stroke" viewBox="0 0 24 24"><path d="M11 7L6 12l5 5"/><path d="M18 7l-5 5 5 5"/></svg>
              </button>
              <button class="ctrl" id="btnFwd10" title="Vpřed o 10 s (L)">
                <svg class="stroke" viewBox="0 0 24 24"><path d="M13 7l5 5-5 5"/><path d="M6 7l5 5-5 5"/></svg>
              </button>

              <div class="vol-wrap">
                <button class="ctrl" id="btnMute" title="Ztlumit (M)">
                  <svg viewBox="0 0 24 24" id="volIcon"><path d="M3 9v6h4l5 5V4L7 9H3zm13.5 3A4.5 4.5 0 0 0 14 7.97v8.05c1.48-.73 2.5-2.25 2.5-4.02zM14 3.23v2.06c2.89.86 5 3.54 5 6.71s-2.11 5.85-5 6.71v2.06c4.01-.91 7-4.49 7-8.77s-2.99-7.86-7-8.77z"/></svg>
                </button>
                <input class="vol-slider" id="volSlider" type="range" min="0" max="1" step="0.02" value="1" />
              </div>

              <div class="time-text" id="timeText">0:00 <span>/ 0:00</span></div>
            </div>

            <div class="group">
              <div class="menu-anchor">
                <button class="ctrl" id="btnCC" title="Titulky">
                  <svg class="stroke" viewBox="0 0 24 24"><rect x="3" y="5" width="18" height="14" rx="2.5"/><path d="M10.5 10.2a2.2 2.2 0 1 0 0 3.6M17 10.2a2.2 2.2 0 1 0 0 3.6"/></svg>
                </button>
                <div class="popup-menu" id="ccMenu"></div>
              </div>

              <div class="menu-anchor">
                <button class="ctrl" id="btnSettings" title="Nastavení přehrávání">
                  <svg class="stroke" viewBox="0 0 24 24"><circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09a1.65 1.65 0 0 0-1-1.51 1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09a1.65 1.65 0 0 0 1.51-1 1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9c0 .66.39 1.26 1 1.51H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z"/></svg>
                </button>
                <div class="popup-menu" id="settingsMenu">
                  <div class="menu-title">Rychlost přehrávání</div>
                  <div class="speed-pills" id="speedPills">
                    <button type="button" class="speed-pill" data-speed="0.5">0.5×</button>
                    <button type="button" class="speed-pill" data-speed="0.75">0.75×</button>
                    <button type="button" class="speed-pill active" data-speed="1">1×</button>
                    <button type="button" class="speed-pill" data-speed="1.25">1.25×</button>
                    <button type="button" class="speed-pill" data-speed="1.5">1.5×</button>
                    <button type="button" class="speed-pill" data-speed="2">2×</button>
                  </div>
                  <div class="menu-sep"></div>
                  <button type="button" class="menu-item" id="optLoop">
                    <span>Opakovat video</span>
                    <span class="val" id="optLoopVal">Vyp</span>
                  </button>
                  <button type="button" class="menu-item" id="optNative">
                    <span>Výchozí přehrávač</span>
                    <span class="val">↩</span>
                  </button>
                </div>
              </div>

              <button class="ctrl" id="btnDownload" title="Stáhnout video">
                <svg class="stroke" viewBox="0 0 24 24"><path d="M12 4v12M7.5 11.5L12 16l4.5-4.5M5 20h14"/></svg>
              </button>

              <button class="ctrl" id="btnPiP" title="Obraz v obraze / Picture-in-Picture (P)">
                <svg class="stroke" viewBox="0 0 24 24"><rect x="3" y="5" width="18" height="14" rx="2"/><rect x="11" y="11" width="7.5" height="5.5" rx="1" fill="currentColor" stroke="none"/></svg>
              </button>

              <button class="ctrl" id="btnFull" title="Celá obrazovka (F)">
                <svg class="stroke" viewBox="0 0 24 24" id="fullIcon"><path d="M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5"/></svg>
              </button>
            </div>
          </div>
        </div>
      </div>
    `;

    const el = (id) => shadow.getElementById(id);
    const layer = el('layer');
    const surface = el('surface');
    const controls = el('controls');
    const btnPlay = el('btnPlay');
    const playIcon = el('playIcon');
    const btnBack10 = el('btnBack10');
    const btnFwd10 = el('btnFwd10');
    const btnMute = el('btnMute');
    const volIcon = el('volIcon');
    const volSlider = el('volSlider');
    const timeText = el('timeText');
    const progressWrap = el('progressWrap');
    const bufferedBar = el('buffered');
    const playedBar = el('played');
    const thumb = el('thumb');
    const timeTip = el('timeTip');
    const btnCC = el('btnCC');
    const ccMenu = el('ccMenu');
    const btnSettings = el('btnSettings');
    const settingsMenu = el('settingsMenu');
    const optLoop = el('optLoop');
    const optLoopVal = el('optLoopVal');
    const optNative = el('optNative');
    const btnDownload = el('btnDownload');
    const btnPiP = el('btnPiP');
    const btnFull = el('btnFull');
    const fullIcon = el('fullIcon');
    const pulse = el('pulse');
    const pulseIcon = el('pulseIcon');
    const toast = el('toast');

    let idleTimer = null;
    let pulseTimer = null;
    let toastTimer = null;
    let dragging = false;

    const showToast = (msg) => {
      toast.textContent = msg;
      toast.classList.add('show');
      clearTimeout(toastTimer);
      toastTimer = setTimeout(() => toast.classList.remove('show'), 1400);
    };

    const flashPulse = (isPlayingNow) => {
      pulseIcon.innerHTML = isPlayingNow
        ? '<path d="M8 5v14l11-7z"/>'
        : '<rect x="6" y="5" width="4" height="14" rx="1"/><rect x="14" y="5" width="4" height="14" rx="1"/>';
      pulse.classList.add('show');
      clearTimeout(pulseTimer);
      pulseTimer = setTimeout(() => pulse.classList.remove('show'), 380);
    };

    const resetIdle = () => {
      layer.classList.remove('idle');
      clearTimeout(idleTimer);
      if (!video.paused && !settingsMenu.classList.contains('open') && !ccMenu.classList.contains('open')) {
        idleTimer = setTimeout(() => layer.classList.add('idle'), 2400);
      }
    };

    const updatePlayState = () => {
      const playing = !video.paused && !video.ended;
      layer.classList.toggle('playing', playing);
      playIcon.innerHTML = playing
        ? '<rect x="6" y="5" width="4" height="14" rx="1"/><rect x="14" y="5" width="4" height="14" rx="1"/>'
        : '<path d="M8 5v14l11-7z"/>';
      resetIdle();
    };

    const updateVolumeUI = () => {
      const muted = video.muted || video.volume === 0;
      volSlider.value = muted ? '0' : String(video.volume);
      volIcon.innerHTML = muted
        ? '<path d="M3 9v6h4l5 5V4L7 9H3zm13.59 3l3.3 3.29-1.41 1.41L15.17 13.4l-3.29 3.3-1.41-1.41 3.3-3.29-3.3-3.3 1.41-1.41 3.29 3.3 3.31-3.3 1.41 1.41L16.59 12z"/>'
        : video.volume < 0.5
          ? '<path d="M5 9v6h4l5 5V4L9 9H5zm11.5 3A4.5 4.5 0 0 0 14 7.97v8.05c1.48-.73 2.5-2.25 2.5-4.02z"/>'
          : '<path d="M3 9v6h4l5 5V4L7 9H3zm13.5 3A4.5 4.5 0 0 0 14 7.97v8.05c1.48-.73 2.5-2.25 2.5-4.02zM14 3.23v2.06c2.89.86 5 3.54 5 6.71s-2.11 5.85-5 6.71v2.06c4.01-.91 7-4.49 7-8.77s-2.99-7.86-7-8.77z"/>';
    };

    const updateProgressUI = () => {
      const dur = video.duration || 0;
      const cur = video.currentTime || 0;
      const pct = dur > 0 ? Math.min(100, (cur / dur) * 100) : 0;
      playedBar.style.width = pct + '%';
      thumb.style.left = pct + '%';
      timeText.innerHTML = `${formatTime(cur)} <span>/ ${formatTime(dur)}</span>`;

      if (video.buffered && video.buffered.length > 0 && dur > 0) {
        const end = video.buffered.end(video.buffered.length - 1);
        bufferedBar.style.width = Math.min(100, (end / dur) * 100) + '%';
      }
    };

    const togglePlay = () => {
      if (video.paused || video.ended) {
        video.play().catch(() => {});
        flashPulse(true);
      } else {
        video.pause();
        flashPulse(false);
      }
    };

    const seekAt = (clientX) => {
      const rect = progressWrap.getBoundingClientRect();
      const ratio = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
      if (isFinite(video.duration)) {
        video.currentTime = ratio * video.duration;
        updateProgressUI();
      }
    };

    const renderCCMenu = () => {
      const tracks = Array.from(video.textTracks || []);
      if (tracks.length === 0) {
        btnCC.classList.add('disabled');
        ccMenu.innerHTML = `<div class="menu-title">Titulky</div><div class="menu-item" style="color:#7e8db0;cursor:default">Žádné titulky k dispozici</div>`;
        return;
      }
      btnCC.classList.remove('disabled');
      const anyActive = tracks.some((t) => t.mode === 'showing');
      btnCC.classList.toggle('active', anyActive);
      ccMenu.innerHTML =
        `<div class="menu-title">Titulky</div>` +
        `<button type="button" class="menu-item" data-track="-1"><span>Vypnuto</span><span class="val">${anyActive ? '' : '✓'}</span></button>` +
        tracks
          .map((t, idx) => {
            const label = t.label || t.language || `Stopa ${idx + 1}`;
            return `<button type="button" class="menu-item" data-track="${idx}"><span>${label}</span><span class="val">${t.mode === 'showing' ? '✓' : ''}</span></button>`;
          })
          .join('');
      ccMenu.querySelectorAll('[data-track]').forEach((b) => {
        b.addEventListener('click', () => {
          const picked = Number(b.dataset.track);
          tracks.forEach((t, i) => {
            t.mode = i === picked ? 'showing' : 'hidden';
          });
          renderCCMenu();
          ccMenu.classList.remove('open');
        });
      });
    };

    const togglePiP = async () => {
      try {
        if (document.pictureInPictureElement === video) {
          await document.exitPictureInPicture();
        } else if (document.pictureInPictureEnabled && video.requestPictureInPicture) {
          await video.requestPictureInPicture();
        } else {
          showToast('PiP není pro toto video podporováno');
        }
      } catch {
        showToast('PiP se nepodařilo spustit');
      }
    };

    const toggleFullscreen = async () => {
      try {
        if (document.fullscreenElement === wrapper) {
          await document.exitFullscreen();
        } else {
          await wrapper.requestFullscreen();
        }
      } catch {}
    };

    const closeMenus = () => {
      settingsMenu.classList.remove('open');
      ccMenu.classList.remove('open');
    };

    // Wire events
    surface.addEventListener('click', () => {
      if (settingsMenu.classList.contains('open') || ccMenu.classList.contains('open')) {
        closeMenus();
        return;
      }
      togglePlay();
    });
    surface.addEventListener('dblclick', toggleFullscreen);
    btnPlay.addEventListener('click', togglePlay);
    btnBack10.addEventListener('click', () => {
      video.currentTime = Math.max(0, (video.currentTime || 0) - 10);
      showToast('−10 s');
    });
    btnFwd10.addEventListener('click', () => {
      video.currentTime = Math.min(video.duration || Infinity, (video.currentTime || 0) + 10);
      showToast('+10 s');
    });
    btnMute.addEventListener('click', () => {
      video.muted = !video.muted;
      if (!video.muted && video.volume === 0) video.volume = 0.8;
      updateVolumeUI();
    });
    volSlider.addEventListener('input', () => {
      video.volume = Number(volSlider.value);
      video.muted = video.volume === 0;
      updateVolumeUI();
    });

    progressWrap.addEventListener('pointerdown', (e) => {
      dragging = true;
      progressWrap.classList.add('dragging');
      progressWrap.setPointerCapture(e.pointerId);
      seekAt(e.clientX);
    });
    progressWrap.addEventListener('pointermove', (e) => {
      const rect = progressWrap.getBoundingClientRect();
      const ratio = Math.max(0, Math.min(1, (e.clientX - rect.left) / rect.width));
      timeTip.style.left = (ratio * 100) + '%';
      timeTip.textContent = formatTime(ratio * (video.duration || 0));
      if (dragging) seekAt(e.clientX);
    });
    progressWrap.addEventListener('pointerup', (e) => {
      dragging = false;
      progressWrap.classList.remove('dragging');
      try { progressWrap.releasePointerCapture(e.pointerId); } catch {}
    });

    btnCC.addEventListener('click', (e) => {
      e.stopPropagation();
      settingsMenu.classList.remove('open');
      renderCCMenu();
      ccMenu.classList.toggle('open');
      resetIdle();
    });

    btnSettings.addEventListener('click', (e) => {
      e.stopPropagation();
      ccMenu.classList.remove('open');
      settingsMenu.classList.toggle('open');
      resetIdle();
    });

    shadow.querySelectorAll('.speed-pill').forEach((pill) => {
      pill.addEventListener('click', () => {
        const sp = Number(pill.dataset.speed);
        video.playbackRate = sp;
        shadow.querySelectorAll('.speed-pill').forEach((p) => p.classList.toggle('active', p === pill));
        showToast(`Rychlost ${sp}×`);
      });
    });

    optLoop.addEventListener('click', () => {
      video.loop = !video.loop;
      optLoopVal.textContent = video.loop ? 'Zap' : 'Vyp';
      showToast(video.loop ? 'Opakování zapnuto' : 'Opakování vypnuto');
    });

    optNative.addEventListener('click', () => {
      video.dataset.aetherDisabled = '1';
      video.controls = true;
      host.remove();
      if (!isTheater && wrapper.parentElement) {
        wrapper.parentElement.insertBefore(video, wrapper);
        wrapper.remove();
      }
    });

    btnDownload.addEventListener('click', () => {
      const src = video.currentSrc || video.src;
      if (src) {
        triggerDownload(src);
        showToast('Stahování zahájeno');
      } else {
        showToast('Zdroj videa nelze stáhnout');
      }
    });

    btnPiP.addEventListener('click', togglePiP);
    btnFull.addEventListener('click', toggleFullscreen);

    wrapper.addEventListener('mousemove', resetIdle);
    wrapper.addEventListener('mouseenter', resetIdle);
    wrapper.addEventListener('mouseleave', () => {
      if (!video.paused && !settingsMenu.classList.contains('open')) {
        layer.classList.add('idle');
      }
    });
    controls.addEventListener('click', (e) => e.stopPropagation());

    document.addEventListener('fullscreenchange', () => {
      const isFs = document.fullscreenElement === wrapper;
      fullIcon.innerHTML = isFs
        ? '<path d="M9 4v5H4M15 4v5h5M9 20v-5H4M15 20v-5h5"/>'
        : '<path d="M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5"/>';
    });

    // Keyboard shortcuts when theater mode or hovering wrapper
    let hovered = isTheater;
    wrapper.addEventListener('mouseenter', () => { hovered = true; });
    wrapper.addEventListener('mouseleave', () => { if (!isTheater) hovered = false; });

    document.addEventListener('keydown', (e) => {
      if (!hovered && document.fullscreenElement !== wrapper) return;
      const tag = (document.activeElement && document.activeElement.tagName || '').toLowerCase();
      if (tag === 'input' || tag === 'textarea') return;
      const k = e.key.toLowerCase();
      if (k === ' ' || k === 'k') { e.preventDefault(); togglePlay(); }
      else if (k === 'arrowleft') { e.preventDefault(); video.currentTime = Math.max(0, (video.currentTime || 0) - 5); showToast('−5 s'); }
      else if (k === 'arrowright') { e.preventDefault(); video.currentTime = Math.min(video.duration || Infinity, (video.currentTime || 0) + 5); showToast('+5 s'); }
      else if (k === 'j') { e.preventDefault(); video.currentTime = Math.max(0, (video.currentTime || 0) - 10); showToast('−10 s'); }
      else if (k === 'l') { e.preventDefault(); video.currentTime = Math.min(video.duration || Infinity, (video.currentTime || 0) + 10); showToast('+10 s'); }
      else if (k === 'm') { e.preventDefault(); video.muted = !video.muted; updateVolumeUI(); showToast(video.muted ? 'Ztlumeno' : 'Zvuk zapnut'); }
      else if (k === 'f') { e.preventDefault(); toggleFullscreen(); }
      else if (k === 'p') { e.preventDefault(); togglePiP(); }
    });

    video.addEventListener('play', updatePlayState);
    video.addEventListener('pause', updatePlayState);
    video.addEventListener('ended', updatePlayState);
    video.addEventListener('timeupdate', updateProgressUI);
    video.addEventListener('progress', updateProgressUI);
    video.addEventListener('loadedmetadata', () => {
      updateProgressUI();
      renderCCMenu();
    });
    video.addEventListener('volumechange', updateVolumeUI);

    updatePlayState();
    updateVolumeUI();
    updateProgressUI();
    renderCCMenu();
  }

  function scan() {
    const standalone = isStandaloneVideoPage();
    document.querySelectorAll('video').forEach((v) => {
      enhanceVideo(v, standalone);
    });
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', () => {
      scan();
      setTimeout(scan, 400);
    });
  } else {
    scan();
    setTimeout(scan, 400);
  }

  const mo = new MutationObserver(() => scan());
  if (document.documentElement) {
    mo.observe(document.documentElement, { childList: true, subtree: true });
  }
})();
