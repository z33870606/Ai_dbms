// 側欄分區與進入規則共用同一套分法（頁面順序以後端為準，各區照這個順序）：
// 我的頁面＝有限定職務、而且這個人有該職務；共用＝沒有限定職務；其他職務＝其餘（只有管理者會拿到）。
export function groupPages(pages, roleIds) {
  const mine = [], shared = [], others = [];
  for (const page of pages || []) {
    const roles = page.roleIds || [];
    if (!roles.length) shared.push(page);
    else if (roles.some(id => roleIds.includes(id))) mine.push(page);
    else others.push(page);
  }
  return { mine, shared, others };
}

/** 登入後先進「我的頁面」第一頁，沒有就進「共用」第一頁；都沒有回傳 null。 */
export function landingPage(groups) {
  return groups.mine[0] || groups.shared[0] || null;
}

/** 把 moving 移到 target 前面（after＝後面），回傳新的全部頁面 Id 順序。 */
export function movePage(ids, moving, target, after = false) {
  if (moving === target) return ids;
  const rest = ids.filter(id => id !== moving);
  const index = rest.indexOf(target);
  if (index < 0) return ids;
  rest.splice(after ? index + 1 : index, 0, moving);
  return rest;
}
