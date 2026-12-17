const API = location.port === '5000' ? '' : 'http://localhost:5000';
const loginPage = location.port === '5000' ? '/' : '/index.html';
const adminPage = location.port === '5000' ? '/admin' : '/admin.html';
const user = JSON.parse(sessionStorage.getItem('iot-session-user') || 'null');
const auth = { Authorization: `Bearer ${sessionStorage.getItem('iot-session-token') || ''}` };
if (!user || user.actorId !== 'administrator') location.replace(loginPage);
else {
  document.querySelectorAll('a[href="/admin"]').forEach(link => { link.href = adminPage; });
  document.querySelector('#admin-name').textContent = user.username;
  document.querySelector('#today').textContent = new Intl.DateTimeFormat('vi-VN', { dateStyle: 'full' }).format(new Date());
  document.querySelector('#logout').addEventListener('click', () => { sessionStorage.clear(); location.href = loginPage; });
  const form = document.querySelector('#sensor-form'), message = document.querySelector('#form-message'), submit = form.querySelector('button');
  const esc = value => String(value ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
  async function refresh() {
    const response = await fetch(`${API}/api/sensors`, { headers: auth }), sensors = await response.json();
    document.querySelector('#total-count').textContent = sensors.length;
    document.querySelector('#nav-count').textContent = sensors.length;
    document.querySelector('#active-count').textContent = sensors.filter(s => s.status === 'active').length;
    document.querySelector('#threshold-count').textContent = sensors.filter(s => s.min !== null || s.max !== null).length;
    document.querySelector('#list-count').textContent = `${sensors.length} cảm biến`;
    document.querySelector('#empty-state').hidden = sensors.length > 0;
    document.querySelector('#sensor-rows').innerHTML = sensors.map(s => `<tr><td><div class="sensor-name"><span class="sensor-dot">◉</span><span><b>${esc(s.name)}</b><small>${esc(s.code)}</small></span></div></td><td>${esc(s.type)}</td><td>${esc(s.location)}</td><td>${s.min ?? '−∞'} – ${s.max ?? '+∞'} ${esc(s.unit)}</td><td><span class="status"><i></i> Hoạt động</span></td><td><button class="delete" data-code="${esc(s.code)}" title="Xóa cảm biến" aria-label="Xóa ${esc(s.name)}">×</button></td></tr>`).join('');
    document.querySelectorAll('.delete').forEach(button => button.addEventListener('click', async () => {
      if (!confirm(`Xóa cảm biến ${button.dataset.code}?`)) return;
      const result = await fetch(`${API}/api/sensors/${encodeURIComponent(button.dataset.code)}`, { method: 'DELETE', headers: auth });
      if (result.ok) refresh();
    }));
  }
  form.addEventListener('submit', async event => {
    event.preventDefault(); message.textContent = ''; message.className = '';
    const data = Object.fromEntries(new FormData(form));
    const payload = { code: data.code, name: data.name, type: data.type, location: data.location, unit: data.unit, min: data.min === '' ? null : Number(data.min), max: data.max === '' ? null : Number(data.max) };
    submit.disabled = true; submit.textContent = 'Đang gửi yêu cầu…';
    try {
      const response = await fetch(`${API}/api/sensors`, { method: 'POST', headers: {...auth, 'Content-Type':'application/json'}, body: JSON.stringify(payload) });
      const result = await response.json();
      if (!response.ok) throw new Error(result.message || 'Không thể đăng ký cảm biến.');
      message.textContent = `✓ ${result.message}`; message.className = 'success'; form.reset(); await refresh();
    } catch (error) { message.textContent = error.message === 'Failed to fetch' ? 'Không kết nối được máy chủ.' : error.message; message.className = 'error'; }
    finally { submit.disabled = false; submit.innerHTML = '<span>＋</span> Gửi yêu cầu đăng ký'; }
  });
  refresh().catch(() => { message.textContent = 'Không tải được danh sách. Hãy kiểm tra kết nối máy chủ.'; message.className = 'error'; });
}
