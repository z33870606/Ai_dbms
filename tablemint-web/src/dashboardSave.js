import { api } from './api';
import { MAX_WIDGETS } from './dashboard';
import { store } from './store';

// 頁面直接保存：每個動作都是「讀最新版本 → 改 → 用版本號寫回」，別人剛改過（409）就以最新版本重做一次。

export const dashboardMemoryKey = () => `tablemint_dashboard_${store.currentWorkspaceId || 'local'}`;
export function rememberDashboard(id) { try { localStorage.setItem(dashboardMemoryKey(), id); } catch { /* 不記住不影響使用 */ } }
export function recalledDashboard() { try { return localStorage.getItem(dashboardMemoryKey()) || ''; } catch { return ''; } }

/**
 * 以最新版本修改一個頁面並寫回。change(page) 回傳 { name, widgets, roleIds? }（roleIds 沒給就維持原設定）；
 * 版本衝突時重新讀取再套用一次，仍衝突就把錯誤交給畫面。
 */
export async function updateDashboard(id, change) {
  for (let attempt = 0; ; attempt++) {
    const latest = await api(`/api/dashboards/${id}`);
    const next = change(latest);
    try {
      return await api(`/api/dashboards/${id}`, { method: 'PUT', body: { name: next.name, widgets: next.widgets, roleIds: next.roleIds ?? latest.roleIds, expectedVersion: latest.version } });
    } catch (error) {
      if (error.status !== 409 || attempt >= 1) throw error;
    }
  }
}

/** 把區塊加到最近看的頁面（沒有就建立「總覽」），回傳保存後的頁面。 */
export async function addWidgetToDashboard(widget) {
  const list = await api('/api/dashboards');
  const target = list.find(item => item.id === recalledDashboard()) || list[0];
  if (!target) {
    const created = await api('/api/dashboards', { method: 'POST', body: { name: '總覽', widgets: [widget] } });
    rememberDashboard(created.id);
    return created;
  }
  const saved = await updateDashboard(target.id, latest => {
    if (latest.widgets.length >= MAX_WIDGETS) throw new Error(`「${latest.name}」已有 ${MAX_WIDGETS} 個區塊`);
    return { name: latest.name, widgets: [...latest.widgets, widget] };
  });
  rememberDashboard(saved.id);
  return saved;
}
