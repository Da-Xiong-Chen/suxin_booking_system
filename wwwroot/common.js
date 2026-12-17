(() => {
  'use strict';
  const zone = 'Asia/Taipei';
  const $ = id => document.getElementById(id);
  const el = (tag, cls = '', text = '') => { const node = document.createElement(tag); if (cls) node.className = cls; if (text !== '') node.textContent = text; return node; };
  class ApiError extends Error { constructor(message, status, errors = {}) { super(message); this.status = status; this.errors = errors; } }
  async function api(path, options = {}) {
    const headers = { Accept: 'application/json', ...(options.headers || {}) };
    if (options.body !== undefined) headers['Content-Type'] = 'application/json';
    let response;
    try { response = await fetch(path, { ...options, headers, cache: 'no-store', credentials: 'same-origin', body: options.body === undefined ? undefined : JSON.stringify(options.body) }); }
    catch { throw new ApiError('暫時無法連線，請確認系統已啟動後再試一次。', 0); }
    const content = await response.text();
    let data = {}; try { data = content ? JSON.parse(content) : {}; } catch { }
    if (!response.ok) throw new ApiError(data.title || (response.status === 401 ? '請重新登入管理後台。' : response.status === 429 ? '操作較頻繁，請稍候再試。' : '操作未完成，請稍後再試。'), response.status, data.errors || {});
    return data;
  }
  const dateKey = value => { const parts = new Intl.DateTimeFormat('en-CA', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date(value)); const get = t => parts.find(p => p.type === t).value; return `${get('year')}-${get('month')}-${get('day')}`; };
  const time = value => new Intl.DateTimeFormat('zh-TW', { timeZone: zone, hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(new Date(value));
  const day = value => new Intl.DateTimeFormat('zh-TW', { timeZone: zone, month: 'long', day: 'numeric', weekday: 'short' }).format(new Date(value.includes('T') ? value : `${value}T12:00:00+08:00`));
  const stamp = value => new Intl.DateTimeFormat('zh-TW', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(new Date(value));
  const addDays = (value, count) => { const date = new Date(`${value}T00:00:00Z`); date.setUTCDate(date.getUTCDate() + count); return date.toISOString().slice(0, 10); };
  const statusNames = { confirmed: '已確認', completed: '已完成', cancelled: '已取消' };
  function statusBadge(status) { return el('span', `status status-${status}`, statusNames[status] || status); }
  let toastTimer;
  function toast(message) { const node = $('toast'); if (!node) return; node.textContent = message; node.hidden = false; clearTimeout(toastTimer); toastTimer = setTimeout(() => { node.hidden = true; }, 4000); }
  function errorBox(id, message) { const node = $(id); if (!node) return; node.textContent = message || ''; node.hidden = !message; }
  function errors(prefix, error, fields) { for (const field of fields) { const input = $(`${prefix}-${field}`), message = $(`${prefix}-${field}-error`); const value = error.errors?.[field]?.[0] || ''; if (input) input.setAttribute('aria-invalid', value ? 'true' : 'false'); if (message) message.textContent = value; } }
  function managementUrl(reference, token) { const url = new URL('booking.html', location.href); url.hash = new URLSearchParams({ reference, token }).toString(); return url.href; }
  async function copy(text, success = '已複製。') { try { await navigator.clipboard.writeText(text); toast(success); return true; } catch { toast('瀏覽器未允許複製，請選取文字後手動複製。'); return false; } }
  async function calendar(reference, token) {
    try {
      const response = await fetch(`/api/bookings/${encodeURIComponent(reference)}/calendar`, { headers: { Authorization: `Bearer ${token}` }, cache: 'no-store' });
      if (!response.ok) { let data = {}; try { data = await response.json(); } catch { } throw new Error(data.title || '行事曆下載失敗，請稍後再試。'); }
      const blob = await response.blob(); const url = URL.createObjectURL(blob); const a = el('a'); a.href = url; a.download = `${reference.replace(/[^a-zA-Z0-9-]/g, '')}.ics`; document.body.append(a); a.click(); a.remove(); setTimeout(() => URL.revokeObjectURL(url), 1000); toast('行事曆檔案已下載。');
    } catch (error) { toast(error.message || '行事曆下載失敗。'); }
  }
  function receiptData(node, booking, includeContact = true) {
    node.replaceChildren();
    const rows = [['預約編號', booking.reference], ['諮商服務', booking.serviceLabel], ['心理師', booking.counselorName], ['預約時間', `${day(booking.startAt)} ${time(booking.startAt)}–${time(booking.endAt)}`]];
    if (includeContact) rows.push(['預約姓名', booking.name], ['聯絡手機', booking.phone], ['電子郵件', booking.email || '未填寫']);
    rows.forEach(([label, value]) => { const row = el('div'); row.append(el('dt', '', label), el('dd', '', value || '')); node.append(row); });
  }
  window.BookingUi = { $, el, api, ApiError, zone, dateKey, time, day, stamp, addDays, statusNames, statusBadge, toast, errorBox, errors, managementUrl, copy, calendar, receiptData };
})();
