(() => {
  'use strict';
  const U = window.BookingUi, { $ } = U;
  const state = { reference: '', token: '', booking: null, busy: false };
  function showBooking(booking) {
    state.booking = booking; $('lookup-card').hidden = true; $('managed-booking').hidden = false; U.receiptData($('managed-data'), booking); $('managed-status').replaceChildren(U.statusBadge(booking.status));
    const canCancel = booking.status === 'confirmed' && new Date(booking.startAt) > new Date(); $('cancel-booking').hidden = !canCancel; $('managed-calendar').hidden = booking.status === 'cancelled';
    $('cancel-hint').textContent = booking.status === 'cancelled' ? '這筆預約已取消，原時段不再為你保留。' : booking.status === 'completed' ? '這筆預約已完成。' : canCancel ? '開始時間前可以自行取消，取消後時段會重新開放。' : '預約時間已開始，無法自行取消。';
    $('managed-title').focus();
  }
  async function lookup(event) {
    event?.preventDefault(); if (state.busy) return; const reference = $('lookup-reference').value.trim(), token = $('lookup-token').value.trim(); const errors = {};
    if (!reference) errors.reference = ['請填寫預約編號。']; if (!token) errors.token = ['請填寫預約管理碼。']; U.errors('lookup', { errors }, ['reference', 'token']); if (Object.keys(errors).length) { $(`lookup-${Object.keys(errors)[0]}`).focus(); return; }
    state.busy = true; $('lookup-submit').disabled = true; $('lookup-submit').textContent = '正在查詢…'; $('lookup-loading').hidden = false; U.errorBox('lookup-error', '');
    try { const booking = await U.api(`/api/bookings/${encodeURIComponent(reference)}`, { headers: { Authorization: `Bearer ${token}` } }); state.reference = reference; state.token = token; showBooking(booking); if (location.hash) history.replaceState(null, '', location.pathname + location.search); }
    catch (error) { U.errorBox('lookup-error', error.status === 404 ? '找不到符合的預約，請確認預約編號與管理碼是否正確。' : error.message); }
    finally { state.busy = false; $('lookup-submit').disabled = false; $('lookup-submit').textContent = '查看預約'; $('lookup-loading').hidden = true; }
  }
  async function cancel() {
    if (state.busy || !state.booking) return; state.busy = true; $('confirm-cancel').disabled = true; $('keep-booking').disabled = true; $('confirm-cancel').textContent = '正在取消…';
    try { const booking = await U.api(`/api/bookings/${encodeURIComponent(state.reference)}/cancel`, { method: 'POST', headers: { Authorization: `Bearer ${state.token}` }, body: {} }); $('cancel-dialog').close(); showBooking(booking); $('managed-notice').textContent = '預約已取消，時段已重新開放。'; $('managed-notice').hidden = false; U.toast('預約已取消。'); }
    catch (error) { $('cancel-dialog').close(); U.errorBox('managed-error', error.message); if (error.status === 409) { try { const latest = await U.api(`/api/bookings/${encodeURIComponent(state.reference)}`, { headers: { Authorization: `Bearer ${state.token}` } }); showBooking(latest); } catch { } } }
    finally { state.busy = false; $('confirm-cancel').disabled = false; $('keep-booking').disabled = false; $('confirm-cancel').textContent = '確認取消'; }
  }
  $('lookup-form').addEventListener('submit', lookup); $('cancel-booking').addEventListener('click', () => { U.errorBox('managed-error', ''); $('cancel-description').textContent = `${U.day(state.booking.startAt)} ${U.time(state.booking.startAt)} · ${state.booking.counselorName}`; $('cancel-dialog').showModal(); $('keep-booking').focus(); }); $('keep-booking').addEventListener('click', () => $('cancel-dialog').close()); $('confirm-cancel').addEventListener('click', cancel); $('cancel-dialog').addEventListener('cancel', event => { if (state.busy) event.preventDefault(); });
  $('managed-calendar').addEventListener('click', () => U.calendar(state.reference, state.token)); $('managed-copy').addEventListener('click', () => U.copy(U.managementUrl(state.reference, state.token), '已複製私人預約管理連結。')); $('lookup-another').addEventListener('click', () => { state.reference = ''; state.token = ''; state.booking = null; $('lookup-form').reset(); $('managed-booking').hidden = true; $('managed-data').replaceChildren(); $('managed-notice').hidden = true; $('lookup-card').hidden = false; U.errorBox('lookup-error', ''); U.errorBox('managed-error', ''); $('lookup-reference').focus(); });
  const fragment = new URLSearchParams(location.hash.slice(1)); if (fragment.has('reference') && fragment.has('token')) { $('lookup-reference').value = fragment.get('reference'); $('lookup-token').value = fragment.get('token'); lookup(); }
})();
