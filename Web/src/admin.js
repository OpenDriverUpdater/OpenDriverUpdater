/* OpenDriverUpdater — Admin Panel (vanilla JS) */
import '../style.css';
import './admin.css';
(() => {
  'use strict';

  const API = '/api/admin';
  const CATEGORIES = ['GPU', 'AUDIO', 'NETWORK', 'CHIPSET', 'STORAGE', 'OTHER'];

  let drivers = [];
  let editingId = null;

  // ---- Auth ----
  function getToken() {
    return sessionStorage.getItem('odu_admin_token') || '';
  }
  function setToken(t) {
    sessionStorage.setItem('odu_admin_token', t || '');
    document.getElementById('token-input').value = t || '';
  }
  function authedHeaders(json) {
    const h = {
      Authorization: `Bearer ${getToken()}`,
    };
    if (json) h['Content-Type'] = 'application/json';
    return h;
  }

  async function api(path, opts = {}) {
    const res = await fetch(path, {
      credentials: 'same-origin',
      ...opts,
    });
    if (res.status === 401) {
      showStatus('Unauthorized — check your token.', 'error');
      throw new Error('Unauthorized');
    }
    const body = await res.json().catch(() => ({}));
    if (!res.ok) {
      const msg = body.error || `Request failed (${res.status})`;
      throw new Error(msg);
    }
    return body;
  }

  // ---- UI helpers ----
  function showStatus(msg, kind = 'info') {
    const el = document.getElementById('status');
    el.textContent = msg;
    el.className = `status status--${kind}`;
    el.hidden = false;
    setTimeout(() => (el.hidden = true), 5000);
  }

  function el(tag, cls, text) {
    const n = document.createElement(tag);
    if (cls) n.className = cls;
    if (text !== undefined) n.textContent = text;
    return n;
  }

  // ---- Driver table ----
  function renderDrivers() {
    const tbody = document.getElementById('drivers-tbody');
    tbody.innerHTML = '';
    if (!drivers.length) {
      const tr = el('tr');
      tr.appendChild(el('td', 'admin-table__empty', 'No drivers yet.'));
      tr.colSpan = 8;
      tbody.appendChild(tr);
      return;
    }
    drivers.forEach((d) => {
      const tr = el('tr');
      tr.appendChild(el('td', '', d.driver_name));
      tr.appendChild(el('td', 'admin-table__mono', d.version));
      tr.appendChild(el('td', '', d.category));
      tr.appendChild(el('td', '', d.os_version));
      tr.appendChild(el('td', 'admin-table__mono', d.download_count.toLocaleString()));
      tr.appendChild(el('td', '', d.is_active ? '✓' : '—'));
      const actions = el('td', 'admin-table__actions');

      const editBtn = el('button', 'btn btn--ghost btn--sm', 'Edit');
      editBtn.onclick = () => startEdit(d);
      const delBtn = el('button', 'btn btn--danger btn--sm', 'Delete');
      delBtn.onclick = () => deleteDriver(d);
      actions.appendChild(editBtn);
      actions.appendChild(delBtn);
      tr.appendChild(actions);
      tbody.appendChild(tr);
    });
  }

  async function loadDrivers() {
    const data = await api('/api/drivers', { headers: authedHeaders(false) });
    drivers = data.drivers || [];
    renderDrivers();
  }

  // ---- Form ----
  function resetForm() {
    editingId = null;
    document.getElementById('form-title').textContent = 'Add Driver';
    document.getElementById('driver-form').reset();
    document.getElementById('file').value = '';
  }

  function startEdit(d) {
    editingId = d.id;
    document.getElementById('form-title').textContent = `Edit: ${d.driver_name}`;
    document.getElementById('driver_name').value = d.driver_name;
    document.getElementById('version').value = d.version;
    document.getElementById('category').value = d.category;
    document.getElementById('os_version').value = d.os_version;
    document.getElementById('file_hash_sha256').value = d.file_hash_sha256;
    document.getElementById('file_url').value = d.file_url || '';
    document.getElementById('is_active').checked = !!d.is_active;
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }

  async function onFormSubmit(e) {
    e.preventDefault();
    const payload = {
      driver_name: document.getElementById('driver_name').value.trim(),
      version: document.getElementById('version').value.trim(),
      category: document.getElementById('category').value,
      os_version: document.getElementById('os_version').value.trim(),
      file_hash_sha256: document.getElementById('file_hash_sha256').value.trim(),
      is_active: document.getElementById('is_active').checked,
    };
    const urlVal = document.getElementById('file_url').value.trim();
    if (urlVal) payload.file_url = urlVal;

    try {
      const file = document.getElementById('file').files[0];
      const headers = authedHeaders(true);
      if (editingId) {
        await api(`/api/admin/drivers/${editingId}`, {
          method: 'PUT',
          headers,
          body: JSON.stringify(payload),
        });
        showStatus('Driver updated.');
      } else {
        const idempotencyKey = crypto.randomUUID();
        if (file) {
          const form = new FormData();
          form.append('metadata', JSON.stringify(payload));
          form.append('file', file, file.name);
          headers['Idempotency-Key'] = idempotencyKey;
          await api('/api/admin/drivers', {
            method: 'POST',
            headers,
            body: form,
          });
        } else {
          headers['Idempotency-Key'] = idempotencyKey;
          await api('/api/admin/drivers', {
            method: 'POST',
            headers,
            body: JSON.stringify(payload),
          });
        }
        showStatus('Driver added.');
      }
      resetForm();
      await loadDrivers();
    } catch (err) {
      showStatus(err.message, 'error');
    }
  }

  async function deleteDriver(d) {
    if (!confirm(`Delete "${d.driver_name}" and its R2 file?`)) return;
    try {
      await api(`/api/admin/drivers/${d.id}`, { method: 'DELETE', headers: authedHeaders(false) });
      showStatus('Driver deleted.');
      await loadDrivers();
    } catch (err) {
      showStatus(err.message, 'error');
    }
  }

  function readFileAsBase64(file) {
    return new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => {
        const b64 = String(reader.result).split(',')[1] || '';
        resolve(b64);
      };
      reader.onerror = reject;
      reader.readAsDataURL(file);
    });
  }

  // ---- Announcements ----
  async function onAnnouncementSubmit(e) {
    e.preventDefault();
    const body = {
      title: document.getElementById('ann-title').value.trim(),
      body: document.getElementById('ann-body').value.trim(),
      is_active: true,
    };
    try {
      await api('/api/admin/announcements', {
        method: 'POST',
        headers: authedHeaders(true),
        body: JSON.stringify(body),
      });
      document.getElementById('announcement-form').reset();
      showStatus('Announcement published.');
    } catch (err) {
      showStatus(err.message, 'error');
    }
  }

  async function loadSiteSettings() {
    const data = await api('/api/site-settings');
    const picker = document.getElementById('admin-theme');
    if (picker && data.theme) picker.value = data.theme;
  }

  async function onThemeSubmit(e) {
    e.preventDefault();
    try {
      await api('/api/admin/site-settings', {
        method: 'PUT',
        headers: authedHeaders(true),
        body: JSON.stringify({ theme: document.getElementById('admin-theme').value }),
      });
      showStatus('Site theme updated. Refresh the main site to see it.', 'info');
    } catch (err) {
      showStatus(err.message, 'error');
    }
  }

  // ---- Init ----
  function buildCategoryOptions() {
    const sel = document.getElementById('category');
    CATEGORIES.forEach((c) => {
      const opt = el('option', '', c);
      opt.value = c;
      sel.appendChild(opt);
    });
  }

  function init() {
    buildCategoryOptions();
    document.getElementById('token-save').onclick = () => {
      setToken(document.getElementById('token-input').value.trim());
      loadDrivers().catch((err) => showStatus(err.message, 'error'));
    };
    document.getElementById('token-logout').onclick = () => {
      setToken('');
      drivers = [];
      renderDrivers();
    };
    document.getElementById('driver-form').onsubmit = onFormSubmit;
    document.getElementById('announcement-form').onsubmit = onAnnouncementSubmit;
    document.getElementById('theme-form').onsubmit = onThemeSubmit;
    document.getElementById('btn-cancel').onclick = resetForm;

    // The public driver list does not require admin authentication, so the
    // panel should not appear empty just because no Bearer token is stored.
    loadDrivers().catch((err) => showStatus(err.message, 'error'));
    loadSiteSettings().catch((err) => showStatus(err.message, 'error'));
  }

  document.addEventListener('DOMContentLoaded', init);
})();
