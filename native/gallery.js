// Inserted into the routing plugin's gallery scope by isolated.ps1.
  const discovery = el("div", "mobius-discovery");
  const feedback = el("span", "note");
  feedback.setAttribute("role", "status");
  const retry = el("button", "text mobius-retry", "刷新在线发现");
  const updates = el("button", "text mobius-check-imports", "检查导入组更新");
  updates.title = "向在线目录发送已导入的共享组 ID";
  updates.onclick = async () => {
    updates.disabled = true;
    updates.textContent = "正在检查…";
    try {
      const count = await askUpdates();
      updates.textContent = count ? count + " 个更新 · 返回路由组查看" : "暂无更新";
    } catch {
      updates.textContent = "检查失败 · 重试";
    } finally {
      updates.disabled = false;
    }
  };
  const clear = el("button", "text mobius-clear", "清除缓存");
  clear.title = "清除本来源当前排序的公开列表";
  clear.onclick = async () => {
    const sort = gComm.sort;
    clear.disabled = true;
    const removed = await api("groups/gallery-clear", {sort}).catch(() => false);
    clear.disabled = false;
    if (gComm.sort !== sort || gComm.q || gComm.busy) return;
    if (removed) {
      gComm.list = null;
      gComm.more = false;
      gComm.at = cachedAt = 0;
      cacheUnavailable = false;
    }
    gComm.err = removed ? "缓存已清除" : "缓存清除失败";
    renderGallery();
  };
  const network = el("button", "text mobius-network", "线路设置");
  network.onclick = () => {
    window.mobiusStopDiscovery();
    window.chrome.webview.postMessage("gallery-network");
  };
  discovery.append(feedback, retry, network, clear, updates);
  galSec.append(galHead, discovery, galBody);

  let online, cachedAt, cacheUnavailable;
  window.mobiusStopDiscovery = () => {
    clearTimeout(galTimer);
    gComm.busy = null;
    online?.abort();
  };
  retry.onclick = () => {
    if (!gComm.busy) return askGallery(0);
    window.mobiusStopDiscovery();
    gComm.err = "已取消在线发现";
    renderGallery();
  };
  async function mobiusDiscover(ask) {
    online?.abort();
    const controller = online = new AbortController();
    const start = performance.now();
    const deadline = setTimeout(() => controller.abort(), 6000);
    try {
      if (!ask.page) {
        cachedAt = 0;
        cacheUnavailable = false;
        const key = ask.sort + "\n" + ask.q;
        if (key !== gComm.of) {
          gComm.list = null;
          gComm.more = false;
        }
        if (!ask.q) {
          const cache = await api("groups/gallery-cache", {sort:ask.sort}, null, controller.signal).catch(() => ({Unavailable:true}));
          if (gComm.busy !== ask) return;
          cacheUnavailable = cache.Unavailable;
          if (cache.At) {
            cachedAt = cache.At;
            gComm.list = cache.groups;
            gComm.more = false;
            gComm.of = key;
          }
        }
        renderGallery();
      }
      const data = await api("groups/community", ask, null, controller.signal);
      if (gComm.busy === ask && !ask.page && !ask.q) {
        cachedAt = data.At;
        cacheUnavailable = !cachedAt;
      }
      return data;
    } catch (error) {
      if (controller.signal.aborted || performance.now() - start >= 5990)
        throw new DOMException("在线发现超时", "TimeoutError");
      throw error;
    } finally {
      clearTimeout(deadline);
    }
  }
  function mobiusFeedback() {
    discovery.hidden = !!galShown;
    updates.hidden = !Object.keys(groups?.from || {}).length;
    retry.textContent = gComm.busy ? "取消刷新" : "刷新在线发现";
    const state = gComm.busy ? "正在读取在线目录…" : gComm.err || "已刷新";
    const age = Math.floor((Date.now() - cachedAt) / 60000);
    const elapsed = age >= 60 ? Math.floor(age / 60) + " 小时前" : age + " 分钟前";
    const stamp = cachedAt ? "缓存于 " + new Date(cachedAt).toLocaleString() + (age ? "（" + elapsed + "）" : "（刚刚）") :
      cacheUnavailable ? "缓存不可用" : gComm.q ? "搜索结果仅本次显示" : "暂无缓存";
    clear.hidden = !!gComm.q || (!cachedAt && !cacheUnavailable);
    clear.disabled = !!gComm.busy;
    feedback.textContent = state + " · " + stamp + (cachedAt && age >= 1440 ? " · 已过期" : "");
  }
