// An existing queue entry is the only accepted playback source. No URLs,
// external service, generic dispatch requests, playlist writes or UI events.
(() => {
  let modules;
  let store, playerApp;
  const removeAction = "playingList/removeItemFromCurPlayingListByIds";
  function playerStore() {
    if (store) return store;
    const direct = window.__cm_bridge__?.store?.app;
    if (direct?._store?.dispatch && direct._store.getState) {
      playerApp = direct;
      return (store = direct._store);
    }
    if (!modules && Array.isArray(window.webpackJsonp)) {
      const key = "tblQueue" + Date.now();
      const init = (_module, _exports, require) => { modules = require.c; };
      window.webpackJsonp.push([[key], { [key]: init }, [[key]]]);
    }
    // Use the live player store from already loaded modules only.
    for (const mod of Object.values(modules || {})) {
      try {
        const api = mod?.exports?.a;
        if (typeof api?.getStore !== "function" || typeof api?.getDispatch !== "function") continue;
        const candidate = api.app?._store;
        if (candidate?.dispatch && candidate?.getState?.()?.playingList) {
          playerApp = api.app;
          return (store = candidate);
        }
      } catch { /* Some optional module exports may be unavailable. */ }
    }
    return null;
  }

  const idOf = row => String(row?.track?.id ?? row?.trackId ?? row?.resourceId ?? "");
  const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
  const decimalId = id => typeof id === "string" && /^[1-9][0-9]{0,18}$/.test(id);
  const fresh = req => req && typeof req.nonce === "string" && /^[0-9a-f]{32}$/.test(req.nonce) &&
    Number.isSafeInteger(req.expires) && req.expires > Date.now() && req.expires <= Date.now() + 6000;
  const valid = req =>
    Number.isSafeInteger(req.count) && req.count > 0 && req.count <= 20000 &&
    decimalId(req.id) &&
    ((req.version === 1 && (req.mode === "play" || req.mode === "check")) ||
     (req.version === 2 && (req.mode === "remove" || req.mode === "checkRemove") &&
      Number.isSafeInteger(req.index) && req.index >= 0 && req.index < req.count &&
      Array.isArray(req.expected) && req.expected.length === req.count &&
      req.expected[req.index] === req.id && req.expected.every(decimalId)));

  function matchesOrder(list, ids) {
    if (list.length !== ids.length) return false;
    if (list.every((row, i) => idOf(row) === ids[i])) return true;
    // Shuffle may store rows physically in a different order. Sort a copy
    // by the same displayOrder metadata that the taskbar reader uses.
    if (!list.every(row => Number.isSafeInteger(row?.displayOrder))) return false;
    return [...list].sort((a,b) => a.displayOrder - b.displayOrder)
      .every((row, i) => idOf(row) === ids[i]);
  }

  async function removeOne(api, list, item, req) {
    if (item.resourceType !== "track" || String(item.resourceId) !== req.id ||
        !decimalId(String(item.id)) || !matchesOrder(list, req.expected) ||
        list.filter(row => String(row?.resourceId) === req.id).length !== 1 ||
        list.filter(row => String(row?.id) === String(item.id)).length !== 1) return "changed";
    const model = Array.isArray(playerApp?._models) &&
      playerApp._models.find(m => m.namespace === "playingList");
    const registered = [model?.effects, model?.reducers].some(group =>
      group && Object.keys(group).some(key => key === removeAction || key === removeAction.split("/")[1]));
    if (req.mode === "checkRemove") return registered ? "registered" : "ready";
    if (model && !registered) return "unsupported";
    if (req.mode !== "remove" || !valid(req)) return "expired";
    const expected = req.expected.filter((_, i) => i !== req.index);
    const before = list.map(idOf);
    const remaining = before.filter(id => id !== req.id);
    try {
      // Only the player's current-queue action is used. Never forward a free-form
      // action name, a collection ID, or a payload supplied by the request.
      api.dispatch({type: removeAction, payload: {
        removeIds: [{id: item.id, resourceId: item.resourceId}], triggerScene: "playingList"
      }});
      const until = Date.now() + 2200;
      do {
        const live = api.getState()?.playingList?.curPlayingList;
        if (!Array.isArray(live)) return "unconfirmed";
        if (live.length === remaining.length && live.every((row,i) => idOf(row) === remaining[i]) &&
            matchesOrder(live, expected)) return "removed";
        if (live.length !== before.length || !live.every((row,i) => idOf(row) === before[i])) return "unconfirmed";
        await delay(100);
      } while (Date.now() < until);
    } catch { /* A dispatched request must never be replayed on a timeout. */ }
    return "unconfirmed";
  }

  async function select(req, stillCurrent) {
    const api = playerStore();
    if (!api) return "unsupported";
    if (!await stillCurrent() || !valid(req)) return "expired";
    const state = api.getState();
    const list = state?.playingList?.curPlayingList;
    if (!Array.isArray(list)) return "unsupported";
    if (list.length !== req.count) return "changed";
    const matches = list.filter(row => idOf(row) === req.id);
    if (matches.length !== 1) return "changed";
    const item = matches[0];
    if (item.resourceType && item.resourceType !== "track") return "unsupported";
    if (req.version === 2) return removeOne(api, list, item, req);
    const before = list.map(idOf);
    if (req.mode === "check") return "ready";
    // This is the native queue action used by the player. Never fall back to
    // playing/play, which also accepts new tracks and can replace the queue.
    api.dispatch({
      type: "playing/playOneTrackInPlayingList",
      payload: { item, switchType: "call", flag: 0, triggerScene: "playingList" }
    });
    await delay(220);
    const after = api.getState()?.playingList?.curPlayingList;
    if (!Array.isArray(after) || after.length !== before.length ||
        after.some((row, i) => idOf(row) !== before[i])) return "changed";
    return "sent";
  }

  plugin.onLoad(() => {
    const fs = betterncm.fs;
    const dir = plugin.pluginPath + "/";
    const request = dir + "request.json";
    const read = async () => JSON.parse(await fs.readFileText(request));
    const handled = new Map();
    async function poll() {
      try {
        if (!(await fs.exists(request))) return;
        const req = await read();
        if (!fresh(req) || handled.has(req.nonce)) return;
        const ping = req.version === 3 && req.mode === "ping";
        if (!ping && !valid(req)) return;
        for (const [key, expires] of handled) if (expires < Date.now()) handled.delete(key);
        handled.set(req.nonce, req.expires);
        let status;
        try { status = ping ? "pong" : await select(req, async () => (await read()).nonce === req.nonce); }
        catch { status = "unsupported"; }
        const reply = JSON.stringify({ nonce: req.nonce, status });
        await fs.writeFile(dir + "reply.json", new Blob([reply]));
      } catch { /* The app can gracefully cancel by unlinking its request. */ }
      finally { setTimeout(poll, 400); }
    }
    poll();
  });
})();
