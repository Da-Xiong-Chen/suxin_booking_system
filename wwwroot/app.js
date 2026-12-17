(() => {
  'use strict';
  const U = window.BookingUi, { $, el } = U;
  const state = { config: null, step: 1, service: null, counselorId: null, month: '', day: '', slots: [], slot: null, loading: false, submitting: false, requestId: 0, receipt: null };
  const service = () => state.config?.services.find(s => s.id === state.service);
  const counselor = () => state.config?.counselors.find(c => c.id === state.counselorId);
  function summary() {
    $('summary-service').textContent = service()?.name || '尚未選擇';
    $('summary-counselor').textContent = counselor()?.name || '尚未選擇';
    $('selected-counselor').textContent = counselor() ? `目前選擇：${counselor().name}` : '請選擇一位心理師';
    $('summary-time').textContent = state.slot ? `${U.day(state.slot.startAt)} ${U.time(state.slot.startAt)}–${U.time(state.slot.endAt)}` : '尚未選擇';
    $('edit-selection').hidden = state.step !== 3 || !!state.receipt;
    $('contact-review').textContent = state.slot ? `${service()?.name} · ${counselor()?.name} · ${U.day(state.slot.startAt)} ${U.time(state.slot.startAt)}` : '';
    $('next-step').disabled = state.loading || (state.step === 1 ? !state.service : !state.slot);
  }
  function setStep(step, focus = true) {
    state.step = step;
    [1, 2, 3].forEach(n => { $(`step-${n}`).hidden = n !== step; const progress = $(`progress-${n}`); progress.classList.toggle('active', n === step); progress.classList.toggle('done', n < step); if (n === step) progress.setAttribute('aria-current', 'step'); else progress.removeAttribute('aria-current'); });
    $('back-step').hidden = step === 1; $('navigation-hint').hidden = step !== 1;
    $('next-step').hidden = step === 3; $('submit-booking').hidden = step !== 3;
    $('next-step').textContent = step === 1 ? '選擇心理師與時段' : '填寫聯絡資料';
    if (step === 2 && !state.slots.length) loadSlots();
    summary();
    if (focus) $(step === 1 ? 'service-title' : step === 2 ? 'schedule-title' : 'contact-title').focus();
  }
  function renderServices() {
    const node = $('service-options'); node.replaceChildren();
    state.config.services.forEach(s => {
      const button = el('button', 'service-option'); button.type = 'button'; button.setAttribute('aria-pressed', String(s.id === state.service));
      const symbol = el('span', 'service-symbol', s.id === 'individual' ? '個' : s.id === 'couple' ? '伴' : '家'); symbol.setAttribute('aria-hidden', 'true');
      const text = el('span'); text.append(el('span', 'service-name', s.name), el('span', 'service-description', s.description)); const circle = el('span', 'selection-circle'); circle.setAttribute('aria-hidden', 'true');
      button.append(symbol, text, circle); button.addEventListener('click', () => { state.service = s.id; renderServices(); summary(); $('navigation-hint').textContent = '已選好，接著安排時間'; }); node.append(button);
    });
  }
  function renderCounselors() {
    const node = $('counselor-options'); node.replaceChildren();
    const query = $('counselor-search').value.trim().normalize('NFKC').toLocaleLowerCase('zh-TW');
    const filtered = state.config.counselors.filter(c => `${c.name} ${c.specialty}`.normalize('NFKC').toLocaleLowerCase('zh-TW').includes(query));
    $('counselor-result-count').textContent = query ? `找到 ${filtered.length} 位心理師／共 ${state.config.counselors.length} 位` : `共 ${state.config.counselors.length} 位心理師`;
    $('clear-counselor-search').hidden = !query; $('counselor-no-results').hidden = !!filtered.length;
    filtered.forEach(c => {
      const button = el('button', 'counselor-option'); button.type = 'button'; button.dataset.counselorId = String(c.id); button.setAttribute('aria-pressed', String(c.id === state.counselorId)); button.setAttribute('aria-label', `${c.name}，${c.specialty}`);
      const heading = el('span', 'counselor-card-heading');
      const avatar = el('span', `avatar avatar-${['lavender', 'rose', 'sage'].includes(c.color) ? c.color : 'lavender'}`, c.initials || c.name.slice(-2)); avatar.setAttribute('aria-hidden', 'true');
      heading.append(avatar, el('span', 'counselor-name', c.name)); button.append(heading, el('span', 'counselor-specialty', c.specialty));
      button.addEventListener('click', () => { if (state.counselorId === c.id || state.loading) return; state.counselorId = c.id; state.slot = null; node.querySelectorAll('button').forEach(item => item.setAttribute('aria-pressed', String(Number(item.dataset.counselorId) === c.id))); summary(); loadSlots(); }); node.append(button);
    });
  }
  const monthRange = () => { const [year, month] = state.month.split('-').map(Number); const to = new Date(Date.UTC(year, month, 0)).toISOString().slice(0, 10); return { from: `${state.month}-01`, to }; };
  async function loadSlots() {
    if (!state.config) return;
    const request = ++state.requestId; state.loading = true; U.errorBox('slot-error', ''); $('slot-message').hidden = false; $('slot-message').textContent = '正在讀取可預約時間…'; $('time-options').replaceChildren(); summary();
    const { from, to } = monthRange();
    try { const data = await U.api(`/api/slots?${new URLSearchParams({ counselorId: state.counselorId, from, to })}`); if (request !== state.requestId) return; state.slots = data.items; if (!state.slots.some(s => U.dateKey(s.startAt) === state.day)) state.day = state.slots.find(s => s.isAvailable) ? U.dateKey(state.slots.find(s => s.isAvailable).startAt) : state.slots[0] ? U.dateKey(state.slots[0].startAt) : ''; renderCalendar(); renderTimes(); }
    catch (error) { if (request !== state.requestId) return; state.slots = []; state.day = ''; renderCalendar(); renderTimes(); U.errorBox('slot-error', error.message); }
    finally { if (request === state.requestId) { state.loading = false; summary(); } }
  }
  function renderCalendar() {
    const [year, month] = state.month.split('-').map(Number); $('month-title').textContent = `${year} 年 ${month} 月`;
    $('month-prev').disabled = state.month <= state.config.today.slice(0, 7);
    const latest = new Date(`${state.config.today}T12:00:00Z`); latest.setUTCMonth(latest.getUTCMonth() + 2); $('month-next').disabled = state.month >= latest.toISOString().slice(0, 7);
    const node = $('calendar-grid'); node.replaceChildren(); const start = (new Date(Date.UTC(year, month - 1, 1)).getUTCDay() + 6) % 7; for (let i = 0; i < start; i++) { const blank = el('span', 'calendar-empty'); blank.setAttribute('aria-hidden', 'true'); node.append(blank); }
    const count = new Date(Date.UTC(year, month, 0)).getUTCDate();
    for (let d = 1; d <= count; d++) { const key = `${state.month}-${String(d).padStart(2, '0')}`; const slots = state.slots.filter(s => U.dateKey(s.startAt) === key); const available = slots.filter(s => s.isAvailable).length; const button = el('button', 'calendar-day'); button.type = 'button'; button.disabled = !slots.length; button.setAttribute('aria-pressed', String(state.day === key)); button.setAttribute('aria-label', `${U.day(key)}，${slots.length ? available ? `${available} 個可預約時段` : '時段已滿' : '未開放'}`); button.append(el('span', '', String(d))); if (slots.length) button.append(el('small', '', available ? `${available} 時段` : '已額滿')); button.addEventListener('click', () => { state.day = key; state.slot = null; renderCalendar(); renderTimes(); summary(); }); node.append(button); }
  }
  function renderTimes() {
    const node = $('time-options'); node.replaceChildren(); $('time-heading').textContent = state.day ? `${U.day(state.day)} · 選擇時段` : '選擇預約時段';
    const slots = state.slots.filter(s => U.dateKey(s.startAt) === state.day); $('slot-message').hidden = !!slots.length;
    if (!slots.length) { $('slot-message').textContent = '目前沒有開放時段，可以換一位心理師或查看其他月份。'; return; }
    slots.forEach(slot => { const button = el('button', 'time-option'); button.type = 'button'; button.disabled = !slot.isAvailable; button.setAttribute('aria-pressed', String(state.slot?.id === slot.id)); button.setAttribute('aria-label', `${U.time(slot.startAt)} 至 ${U.time(slot.endAt)}${slot.isAvailable ? '' : '，已額滿'}`); button.append(el('span', '', U.time(slot.startAt)), el('small', '', slot.isAvailable ? `至 ${U.time(slot.endAt)}` : '已額滿')); button.addEventListener('click', () => { state.slot = slot; renderTimes(); summary(); }); node.append(button); });
  }
  function changeMonth(delta) { if (state.loading) return; const date = new Date(`${state.month}-01T12:00:00Z`); date.setUTCMonth(date.getUTCMonth() + delta); state.month = date.toISOString().slice(0, 7); state.slot = null; state.day = ''; loadSlots(); }
  function validateContact() {
    const errors = {}; const name = $('contact-name').value.trim(), phone = $('contact-phone').value.trim(), email = $('contact-email').value.trim();
    if (!name) errors.name = ['請填寫預約姓名。']; else if (name.length > 40) errors.name = ['姓名最多 40 字。'];
    if (!/^09\d{8}$/.test(phone)) errors.phone = ['請填寫 09 開頭、共 10 碼的手機號碼。'];
    if (email && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) errors.email = ['請確認電子郵件格式。'];
    if (!$('contact-consent').checked) errors.consent = ['請勾選預約資料使用說明。'];
    U.errors('contact', { errors }, ['name', 'phone', 'email', 'consent']); const first = Object.keys(errors)[0]; if (first) $(`contact-${first}`).focus(); return { valid: !first, name, phone, email };
  }
  async function submit(event) {
    event.preventDefault(); if (state.submitting || state.step !== 3) return; U.errorBox('submit-error', ''); const contact = validateContact(); if (!contact.valid) return;
    state.submitting = true; $('submit-booking').disabled = true; $('submit-booking').textContent = '正在保留時段…'; $('back-step').disabled = true;
    try { const result = await U.api('/api/bookings', { method: 'POST', body: { slotId: state.slot.id, service: state.service, name: contact.name, phone: contact.phone, email: contact.email, consent: true } }); state.receipt = result; showSuccess(result); }
    catch (error) { U.errors('contact', error, ['name', 'phone', 'email', 'consent']); if (error.status === 409) { state.slot = null; setStep(2); await loadSlots(); U.errorBox('slot-error', '這個時段剛剛已被預約或關閉，請重新選擇一個時段。你的聯絡資料已保留。'); } else { U.errorBox('submit-error', error.message); const first = Object.keys(error.errors || {})[0]; if ($(`contact-${first}`)) $(`contact-${first}`).focus(); } }
    finally { state.submitting = false; $('submit-booking').disabled = false; $('submit-booking').textContent = '確認預約'; $('back-step').disabled = false; }
  }
  function showSuccess(result) {
    $('booking-form').hidden = true; document.querySelector('.steps').hidden = true; $('booking-success').hidden = false; U.receiptData($('success-data'), result.booking); $('success-token').value = result.managementToken; $('manage-booking-link').href = U.managementUrl(result.reference, result.managementToken); $('edit-selection').hidden = true; $('success-title').focus();
  }
  function reset() { state.receipt = null; state.service = null; state.slot = null; state.slots = []; state.month = state.config.today.slice(0, 7); state.day = ''; $('booking-form').reset(); $('booking-form').hidden = false; document.querySelector('.steps').hidden = false; $('booking-success').hidden = true; $('success-token').value = ''; $('success-token').type = 'password'; $('toggle-success-token').textContent = '顯示管理碼'; U.errorBox('submit-error', ''); U.errors('contact', {}, ['name', 'phone', 'email', 'consent']); renderServices(); renderCounselors(); setStep(1); }
  async function init() { U.errorBox('initial-error', ''); $('retry-config').hidden = true; try { state.config = await U.api('/api/config'); state.counselorId = state.config.counselors[0]?.id; state.month = state.config.today.slice(0, 7); renderServices(); renderCounselors(); summary(); } catch (error) { U.errorBox('initial-error', error.message); $('retry-config').hidden = false; $('service-options').replaceChildren(el('p', 'muted', '服務資料尚未載入。')); } }
  $('retry-config').addEventListener('click', init); $('next-step').addEventListener('click', () => { if (!state.config || state.loading) return; if (state.step === 1 && state.service) setStep(2); else if (state.step === 2 && state.slot) setStep(3); }); $('back-step').addEventListener('click', () => { if (!state.submitting) setStep(Math.max(1, state.step - 1)); }); $('edit-selection').addEventListener('click', () => setStep(1)); $('month-prev').addEventListener('click', () => changeMonth(-1)); $('month-next').addEventListener('click', () => changeMonth(1)); $('booking-form').addEventListener('submit', submit); $('copy-management').addEventListener('click', () => { if (state.receipt) U.copy(U.managementUrl(state.receipt.reference, state.receipt.managementToken), '已複製私人預約管理連結。'); }); $('copy-token').addEventListener('click', () => { if (state.receipt) U.copy(state.receipt.managementToken, '已複製預約管理碼。'); }); $('toggle-success-token').addEventListener('click', () => { const input = $('success-token'); input.type = input.type === 'password' ? 'text' : 'password'; $('toggle-success-token').textContent = input.type === 'password' ? '顯示管理碼' : '隱藏管理碼'; }); $('download-calendar').addEventListener('click', () => { if (state.receipt) U.calendar(state.receipt.reference, state.receipt.managementToken); }); $('start-again').addEventListener('click', reset);
  ['name', 'phone', 'email', 'consent'].forEach(field => $(`contact-${field}`).addEventListener('input', () => { $(`contact-${field}`).setAttribute('aria-invalid', 'false'); $(`contact-${field}-error`).textContent = ''; }));
  $('counselor-search').addEventListener('input', () => { if (state.config) renderCounselors(); });
  $('clear-counselor-search').addEventListener('click', () => { $('counselor-search').value = ''; renderCounselors(); $('counselor-search').focus(); });
  $('go-to-calendar').addEventListener('click', () => { $('month-title').focus(); });
  init();
})();
