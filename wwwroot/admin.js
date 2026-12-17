(() => {
  'use strict';
  const U = window.BookingUi, { $, el } = U;
  const state = { config: null, csrf: '', authenticated: false, bookings: [], selected: null, loading: false, saving: false, slotsBusy: false, requestId: 0, slotRequestId: 0, discardAction: null, discardCancel: null, pendingSave: null, appliedStatus: '' };
  async function session() { const result = await U.api('/api/session'); state.csrf = result.csrfToken; state.authenticated = result.authenticated; return result; }
  async function adminApi(path, options = {}) {
    try { return await U.api(path, { ...options, headers: { ...(options.method && options.method !== 'GET' ? { 'X-CSRF-TOKEN': state.csrf } : {}), ...(options.headers || {}) } }); }
    catch (error) { if (error.status === 401) { showLogin(); U.errorBox('login-error', '登入已逾時，請重新登入。'); } throw error; }
  }
  function showLogin() { state.authenticated = false; state.selected = null; state.bookings = []; $('admin-workspace').hidden = true; $('login-section').hidden = false; $('admin-booking-list').replaceChildren(); $('admin-update-form').hidden = true; $('login-submit').disabled = false; $('login-submit').textContent = '登入管理後台'; $('login-password').value = ''; }
  function showWorkspace() { $('login-section').hidden = true; $('admin-workspace').hidden = false; $('login-password').value = ''; loadBookings(); }
  async function login(event) {
    event.preventDefault(); if ($('login-submit').disabled) return; U.errorBox('login-error', ''); const username = $('login-username').value.trim(), password = $('login-password').value;
    if (!username || !password) { U.errorBox('login-error', '請填寫帳號與密碼。'); (!username ? $('login-username') : $('login-password')).focus(); return; }
    $('login-submit').disabled = true; $('login-submit').textContent = '正在登入…';
    try { await session(); await U.api('/api/admin/login', { method: 'POST', headers: { 'X-CSRF-TOKEN': state.csrf }, body: { username, password } }); await session(); showWorkspace(); }
    catch (error) { U.errorBox('login-error', error.status === 401 ? '帳號或密碼不正確，請再確認。' : error.message); }
    finally { $('login-submit').disabled = false; $('login-submit').textContent = '登入管理後台'; }
  }
  const dirty = () => !!state.selected && ($('update-status').value !== state.selected.status || $('update-notes').value.trim() !== (state.selected.internalNotes || '').trim());
  function requestDiscard(action, cancel = null) {
    if (state.saving) return; if (!dirty()) { action(); return; }
    state.discardAction = action; state.discardCancel = cancel; $('discard-dialog').showModal(); $('keep-editing').focus();
  }
  function cancelDiscard() { state.discardCancel?.(); state.discardAction = null; state.discardCancel = null; $('discard-dialog').close(); }
  function updateDirty() { $('save-booking').disabled = state.saving || !dirty(); $('update-notes-count').textContent = `${$('update-notes').value.length.toLocaleString('en-US')} / 1,000`; }
  function renderSelected() {
    const b = state.selected; $('admin-update-form').hidden = !b; $('admin-detail-placeholder').hidden = !!b; U.errorBox('admin-update-error', ''); $('reload-selected').hidden = true;
    if (!b) return;
    $('admin-detail-status').replaceChildren(U.statusBadge(b.status)); $('admin-detail-name').textContent = b.name; $('admin-detail-reference').textContent = b.reference;
    $('admin-detail-service').textContent = `${b.serviceLabel} · ${b.counselorName}`; $('admin-detail-time').textContent = `${U.day(b.startAt)} ${U.time(b.startAt)}–${U.time(b.endAt)}`; $('admin-detail-phone').textContent = `手機：${b.phone}`; $('admin-detail-email').textContent = `Email：${b.email || '未填寫'}`; $('admin-detail-created').textContent = `建立時間 ${U.stamp(b.createdAt)}`;
    $('update-status').value = b.status; $('update-status').disabled = b.status !== 'confirmed'; $('update-status').querySelector('option[value="completed"]').disabled = new Date(b.startAt) > new Date(); $('update-status-hint').textContent = b.status === 'confirmed' ? '諮商開始後才可標記完成；取消時會重新開放時段。' : '已完成與已取消的預約可更新備註，無法改回已確認。'; $('update-notes').value = b.internalNotes || ''; updateDirty();
  }
  function renderBookings(data) {
    ['total', 'confirmed', 'completed', 'cancelled'].forEach(key => $(`stat-${key}`).textContent = data.summary[key]); $('admin-result-count').textContent = `${data.filteredCount} 筆`; const node = $('admin-booking-list'); node.replaceChildren(); $('bookings-empty').hidden = !!data.items.length; $('bookings-table').hidden = !data.items.length;
    data.items.forEach(b => {
      const row = el('tr', b.reference === state.selected?.reference ? 'row-selected' : ''); const who = el('td'); who.dataset.label = '預約人'; who.append(el('span', 'cell-main', b.name)); const ref = el('button', 'ref-button', b.reference); ref.type = 'button'; ref.setAttribute('aria-label', `查看 ${b.reference} 的預約詳情`); ref.addEventListener('click', () => requestDiscard(() => { state.selected = b; renderBookings({ ...data, items: state.bookings }); renderSelected(); })); who.append(ref);
      const service = el('td'); service.dataset.label = '心理師／服務'; service.append(el('span', 'cell-main', b.counselorName), el('span', 'cell-sub', b.serviceLabel)); const when = el('td'); when.dataset.label = '預約時間'; when.append(el('span', 'cell-main', U.day(b.startAt)), el('span', 'cell-sub', `${U.time(b.startAt)}–${U.time(b.endAt)}`)); const status = el('td'); status.dataset.label = '狀態'; status.append(U.statusBadge(b.status)); row.append(who, service, when, status); node.append(row);
    });
  }
  async function loadBookings() {
    if (!state.authenticated) return; const request = ++state.requestId; state.loading = true; $('bookings-loading').hidden = false; $('bookings-table').hidden = true; $('bookings-empty').hidden = true; U.errorBox('bookings-error', '');
    const query = new URLSearchParams(); const status = $('admin-status-filter').value, search = $('admin-search').value.trim(); if (status) query.set('status', status); if (search) query.set('search', search);
    try { const data = await adminApi(`/api/admin/bookings?${query}`); if (request !== state.requestId) return; state.appliedStatus = status; state.bookings = data.items; state.selected = data.items.find(b => b.reference === state.selected?.reference) || data.items[0] || null; renderBookings(data); renderSelected(); }
    catch (error) { if (request !== state.requestId) return; U.errorBox('bookings-error', error.message); }
    finally { if (request === state.requestId) { state.loading = false; $('bookings-loading').hidden = true; } }
  }
  async function saveBooking(payload) {
    if (state.saving || !state.selected) return; state.saving = true; const reference = state.selected.reference; $('save-booking').disabled = true; $('save-booking').textContent = '正在儲存…'; $('admin-confirm-cancel').disabled = true; $('admin-keep-booking').disabled = true; $('update-status').disabled = true; $('update-notes').disabled = true; U.errorBox('admin-update-error', '');
    try { const result = await adminApi(`/api/admin/bookings/${encodeURIComponent(reference)}`, { method: 'PATCH', body: payload }); state.selected = result; $('admin-cancel-dialog').close(); renderSelected(); await loadBookings(); U.toast('預約紀錄已更新。'); }
    catch (error) { $('admin-cancel-dialog').close(); U.errorBox('admin-update-error', error.message); if (error.status === 409) $('reload-selected').hidden = false; }
    finally { state.saving = false; $('save-booking').textContent = '儲存變更'; $('admin-confirm-cancel').disabled = false; $('admin-keep-booking').disabled = false; $('update-status').disabled = state.selected?.status !== 'confirmed'; $('update-notes').disabled = false; state.pendingSave = null; updateDirty(); }
  }
  function submitUpdate(event) {
    event.preventDefault(); if (!state.selected || state.saving || !dirty()) return; const payload = { status: $('update-status').value, internalNotes: $('update-notes').value.trim(), version: state.selected.version };
    if (payload.status === 'cancelled' && state.selected.status === 'confirmed') { state.pendingSave = payload; $('admin-cancel-description').textContent = `${state.selected.name} · ${U.day(state.selected.startAt)} ${U.time(state.selected.startAt)} · ${state.selected.counselorName}`; $('admin-cancel-dialog').showModal(); $('admin-keep-booking').focus(); }
    else saveBooking(payload);
  }
  function switchTab(tab) {
    ['bookings', 'slots'].forEach(name => { $(`tab-${name}`).setAttribute('aria-selected', String(tab === name)); $(`panel-${name}`).hidden = tab !== name; }); if (tab === 'slots') loadSlots();
  }
  function fillCounselors() { ['slot-counselor-filter', 'add-counselor'].forEach(id => { const select = $(id); if (id === 'add-counselor') select.replaceChildren(); state.config.counselors.forEach(c => { const option = el('option', '', c.name); option.value = c.id; select.append(option); }); }); $('slot-from').value = state.config.today; $('slot-to').value = U.addDays(state.config.today, 13); $('add-date').value = U.addDays(state.config.today, 1); $('add-date').min = state.config.today; $('add-date').max = U.addDays(state.config.today, 90); renderAddTimes(); }
  function renderAddTimes() {
    const date = $('add-date').value; const dow = date ? new Date(`${date}T12:00:00Z`).getUTCDay() : -1; const select = $('add-time'); select.replaceChildren(); const start = dow === 6 ? 10 : 13, end = dow === 6 ? 19 : 20;
    if (dow === 0 || dow === -1) { const option = el('option', '', dow === 0 ? '周日未開放' : '請先選擇日期'); option.value = ''; select.append(option); select.disabled = true; }
    else { select.disabled = false; for (let hour = start; hour <= end; hour++) { const value = `${String(hour).padStart(2, '0')}:00`; const option = el('option', '', value); option.value = value; select.append(option); } }
  }
  async function loadSlots() {
    if (!state.authenticated) return; const from = $('slot-from').value, to = $('slot-to').value; U.errorBox('slots-error', '');
    if (!from || !to || from > to || (new Date(to) - new Date(from)) / 86400000 > 30) { U.errorBox('slots-error', '請選擇正確日期範圍，最多可查看 31 天。'); return; }
    const request = ++state.slotRequestId; $('slots-loading').hidden = false; $('slots-empty').hidden = true; $('admin-slot-list').replaceChildren(); const query = new URLSearchParams({ from, to }); if ($('slot-counselor-filter').value) query.set('counselorId', $('slot-counselor-filter').value);
    try { const data = await adminApi(`/api/admin/slots?${query}`); if (request !== state.slotRequestId) return; $('slot-result-count').textContent = `${data.items.length} 筆`; $('slots-empty').hidden = !!data.items.length; const list = $('admin-slot-list');
      data.items.forEach(slot => { const card = el('article', 'slot-admin-card'); card.append(el('span', 'small muted', U.day(slot.startAt)), el('h3', '', `${U.time(slot.startAt)}–${U.time(slot.endAt)}`), el('p', '', slot.counselorName)); const bottom = el('div', 'slot-admin-bottom'); bottom.append(el('span', `status ${slot.isBooked ? 'status-confirmed' : slot.isOpen ? '' : 'status-cancelled'}`, slot.isBooked ? '已有預約' : slot.isOpen ? '開放預約' : '已關閉')); const button = el('button', 'button button-secondary button-small', slot.isOpen ? '關閉時段' : '開放時段'); button.type = 'button'; button.disabled = slot.isBooked || new Date(slot.startAt) <= new Date(); button.setAttribute('aria-label', `${slot.isOpen ? '關閉' : '開放'} ${slot.counselorName} ${U.day(slot.startAt)} ${U.time(slot.startAt)} 時段`); button.addEventListener('click', async () => { if (state.slotsBusy) return; state.slotsBusy = true; button.disabled = true; try { await adminApi(`/api/admin/slots/${slot.id}`, { method: 'PATCH', body: { isOpen: !slot.isOpen } }); await loadSlots(); U.toast(slot.isOpen ? '時段已關閉。' : '時段已開放。'); } catch (error) { U.errorBox('slots-error', error.message); button.disabled = false; } finally { state.slotsBusy = false; } }); bottom.append(button); card.append(bottom); list.append(card); });
    } catch (error) { if (request === state.slotRequestId) U.errorBox('slots-error', error.message); }
    finally { if (request === state.slotRequestId) $('slots-loading').hidden = true; }
  }
  async function addSlot(event) {
    event.preventDefault(); if (state.slotsBusy) return; U.errorBox('add-slot-error', ''); const counselorId = Number($('add-counselor').value), date = $('add-date').value, time = $('add-time').value;
    if (!counselorId || !date || !time) { U.errorBox('add-slot-error', '請選擇心理師、日期及開放時間；周日不開放。'); return; }
    state.slotsBusy = true; $('add-slot-submit').disabled = true; $('add-slot-submit').textContent = '正在新增…';
    try { await adminApi('/api/admin/slots', { method: 'POST', body: { counselorId, date, time } }); $('slot-counselor-filter').value = String(counselorId); $('slot-from').value = date; $('slot-to').value = U.addDays(date, 6); await loadSlots(); U.toast('已新增開放時段。'); }
    catch (error) { const details = Object.values(error.errors || {}).flat().join(' '); U.errorBox('add-slot-error', details || error.message); }
    finally { state.slotsBusy = false; $('add-slot-submit').disabled = false; $('add-slot-submit').textContent = '新增時段'; }
  }
  $('login-form').addEventListener('submit', login);
  $('admin-logout').addEventListener('click', () => requestDiscard(async () => { $('admin-logout').disabled = true; try { await adminApi('/api/admin/logout', { method: 'POST', body: {} }); await session(); showLogin(); U.toast('已登出。'); } catch (error) { U.errorBox('bookings-error', error.message); } finally { $('admin-logout').disabled = false; } }));
  $('admin-search-form').addEventListener('submit', event => { event.preventDefault(); requestDiscard(loadBookings); }); $('admin-status-filter').addEventListener('change', () => requestDiscard(loadBookings, () => { $('admin-status-filter').value = state.appliedStatus; })); $('refresh-bookings').addEventListener('click', () => requestDiscard(loadBookings)); $('clear-booking-filters').addEventListener('click', () => requestDiscard(() => { $('admin-search').value = ''; $('admin-status-filter').value = ''; loadBookings(); }));
  $('update-notes').addEventListener('input', updateDirty); $('update-status').addEventListener('change', updateDirty); $('admin-update-form').addEventListener('submit', submitUpdate); $('reload-selected').addEventListener('click', () => requestDiscard(loadBookings)); $('admin-keep-booking').addEventListener('click', () => { state.pendingSave = null; $('admin-cancel-dialog').close(); }); $('admin-confirm-cancel').addEventListener('click', () => { if (state.pendingSave) saveBooking(state.pendingSave); }); $('admin-cancel-dialog').addEventListener('cancel', event => { if (state.saving) event.preventDefault(); });
  $('keep-editing').addEventListener('click', cancelDiscard); $('discard-dialog').addEventListener('cancel', event => { event.preventDefault(); cancelDiscard(); }); $('discard-changes').addEventListener('click', () => { const action = state.discardAction; state.discardAction = null; state.discardCancel = null; $('discard-dialog').close(); renderSelected(); action?.(); });
  $('tab-bookings').addEventListener('click', () => requestDiscard(() => switchTab('bookings'))); $('tab-slots').addEventListener('click', () => requestDiscard(() => switchTab('slots'))); $('slot-filter-form').addEventListener('submit', event => { event.preventDefault(); loadSlots(); }); $('add-date').addEventListener('change', renderAddTimes); $('add-slot-form').addEventListener('submit', addSlot);
  window.addEventListener('beforeunload', event => { if (dirty()) { event.preventDefault(); event.returnValue = ''; } });
  async function init() {
    try { const [config, current] = await Promise.all([U.api('/api/config'), session()]); state.config = config; fillCounselors(); $('login-submit').disabled = false; $('login-submit').textContent = '登入管理後台'; if (current.authenticated) showWorkspace(); }
    catch (error) { U.errorBox('admin-initial-error', error.message); $('login-submit').textContent = '請重新整理頁面後再試'; }
  }
  init();
})();
