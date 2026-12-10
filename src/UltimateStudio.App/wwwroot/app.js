(() => {
  const pending = new Map();
  let seq = 0;
  let state = null;
  let selectedImagePath = null;
  let selectedJobId = null;

  function sendIpc(action, payload = {}) {
    return new Promise((resolve, reject) => {
      const requestId = `req-${++seq}`;
      pending.set(requestId, { resolve, reject });
      const msg = { requestId, action, payload };
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage(msg);
      } else {
        reject(new Error('WebView2 bridge không khả dụng.'));
      }
    });
  }

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', (event) => {
      const res = typeof event.data === 'string' ? JSON.parse(event.data) : event.data;
      const waiter = pending.get(res.requestId);
      if (!waiter) return;
      pending.delete(res.requestId);
      if (res.ok) waiter.resolve(res.data);
      else waiter.reject(new Error(res.error || 'Lỗi IPC không xác định'));
    });
  }

  function showToast(msg) {
    const el = document.getElementById('status-toast');
    el.textContent = msg;
    el.classList.remove('hidden');
    clearTimeout(showToast._timer);
    showToast._timer = setTimeout(() => el.classList.add('hidden'), 4000);
  }

  function setActiveView(viewId) {
    document.querySelectorAll('.nav-item').forEach((b) => {
      b.classList.toggle('active', b.dataset.view === viewId);
    });
    document.querySelectorAll('.view').forEach((v) => {
      v.classList.toggle('active', v.id === `view-${viewId}`);
    });
    const titles = {
      'overview': 'Tổng quan Ultimate Studio',
      'projects': 'Quản lý dự án',
      'video-pro': 'Video PRO — Lát cắt tạo & nhập clip',
      'accounts': 'Tài khoản Provider & Credit Guard',
      'settings': 'Cài đặt & Log hệ thống'
    };
    document.getElementById('view-title').textContent = titles[viewId] || 'Ultimate Studio';
  }

  function getSelectedProvider() {
    const pid = document.getElementById('provider-select').value;
    return state.providers.find((p) => p.id === pid) || state.providers[0];
  }

  function getSelectedModel() {
    const pid = document.getElementById('provider-select').value;
    const mid = document.getElementById('model-select').value;
    return state.models.find((m) => m.providerId === pid && m.id === mid);
  }

  function refreshModelAndAccountSelectors() {
    const provider = getSelectedProvider();
    if (!provider) return;

    const modeBadge = document.getElementById('provider-mode-badge');
    modeBadge.textContent = provider.integrationMode === 'HandoffOnly'
      ? 'Chế độ: Handoff thủ công (không có public API — chỉ dùng dự phòng)'
      : `Chế độ: Direct API (${provider.baseUrl})`;

    const models = state.models.filter((m) => m.providerId === provider.id);
    const modelSel = document.getElementById('model-select');
    const prevModel = modelSel.value;
    modelSel.innerHTML = models.map((m) => `<option value="${m.id}">${m.displayName}</option>`).join('');
    if (models.some((m) => m.id === prevModel)) modelSel.value = prevModel;

    const accounts = state.accounts.filter((a) => a.providerId === provider.id);
    const accSel = document.getElementById('account-select');
    accSel.innerHTML = accounts.length
      ? accounts.map((a) => `<option value="${a.id}">${a.label} (${a.status})</option>`).join('')
      : '<option value="">(Chưa có tài khoản cho provider này)</option>';

    refreshModelParams();
  }

  async function refreshModelParams() {
    const provider = getSelectedProvider();
    const model = getSelectedModel();
    if (!provider || !model) return;

    const durSel = document.getElementById('duration-select');
    const ratSel = document.getElementById('ratio-select');
    const resSel = document.getElementById('resolution-select');

    durSel.innerHTML = (model.supportedDurationsSec || [4]).map((d) => `<option value="${d}">${d} giây</option>`).join('');
    ratSel.innerHTML = (model.supportedRatios || ['16:9']).map((r) => `<option value="${r}">${r}</option>`).join('');
    resSel.innerHTML = (model.supportedResolutions || ['720p']).map((r) => `<option value="${r}">${r}</option>`).join('');

    const imgBtn = document.getElementById('btn-pick-image');
    imgBtn.disabled = !model.supportsI2V;
    document.getElementById('audio-checkbox').disabled = !model.supportsAudio;
    if (!model.supportsAudio) document.getElementById('audio-checkbox').checked = false;

    document.getElementById('model-capability-line').textContent =
      `Capabilities: ${model.supportsT2V ? 'T2V' : ''}${model.supportsI2V ? ' + I2V' : ''}${model.supportsAudio ? ' + Audio' : ''} • Quota: ${model.quotaScope} (xác minh ${model.lastVerified})`;

    await updateEstimateAndGuard();
  }

  async function updateEstimateAndGuard() {
    const provider = getSelectedProvider();
    const model = getSelectedModel();
    if (!provider || !model) return;

    const accountId = document.getElementById('account-select').value;
    const account = state.accounts.find((a) => a.id === accountId);

    try {
      const est = await sendIpc('job.estimate', {
        projectId: state.activeProjectId,
        providerId: provider.id,
        modelId: model.id,
        accountId,
        prompt: document.getElementById('prompt-input').value,
        durationSec: Number(document.getElementById('duration-select').value || 4),
        aspectRatio: document.getElementById('ratio-select').value || '16:9',
        resolution: document.getElementById('resolution-select').value || '720p',
        includeAudio: document.getElementById('audio-checkbox').checked
      });

      const estBadge = document.getElementById('estimate-badge');
      estBadge.textContent = est.amount != null
        ? `Ước tính: $${Number(est.amount).toFixed(2)} ${est.unit}`
        : `Ước tính: UNKNOWN (${est.unit})`;

      const b = state.budget;
      document.getElementById('budget-detail-line').textContent =
        `Chính sách: ${b.mode} | Duyệt: $${Number(b.approvedLimitUsd).toFixed(2)} | Đang giữ: $${Number(b.reservedUsd).toFixed(2)} | Khả dụng: $${Number(b.availableUsd).toFixed(2)}`;

      let blockReason = '';
      if (provider.integrationMode === 'HandoffOnly') {
        blockReason = 'Provider này chỉ hỗ trợ Handoff thủ công + Import MP4. Hãy chọn Gemini Omni / Vertex AI / MiniMax để gửi qua API, hoặc dùng khối Dự phòng bên dưới.';
      } else if (!account) {
        blockReason = 'Chưa có tài khoản cho provider này. Hãy thêm API key trong mục Tài khoản & Credit.';
      } else if (account.status !== 'Ready') {
        blockReason = `Tài khoản '${account.label}' đang ở trạng thái ${account.status}.`;
      } else if (b.mode === 'Free' || Number(b.approvedLimitUsd) <= 0) {
        blockReason = 'Ngân sách dự án đang là $0.00 (FREE). Cập nhật hạn mức trong Tài khoản & Credit trước khi gửi API trả phí.';
      } else if (est.amount != null && Number(est.amount) > Number(b.availableUsd)) {
        blockReason = `Chi phí ước tính ($${Number(est.amount).toFixed(2)}) vượt ngân sách khả dụng ($${Number(b.availableUsd).toFixed(2)}).`;
      } else if (est.amount == null && !b.allowUnknownCost) {
        blockReason = 'Chi phí ước tính là UNKNOWN và chính sách chưa cho phép gửi khi chưa rõ giá.';
      }

      const reasonEl = document.getElementById('api-block-reason');
      const submitBtn = document.getElementById('btn-submit-api');
      if (blockReason) {
        reasonEl.textContent = blockReason;
        reasonEl.classList.remove('hidden');
        submitBtn.disabled = true;
      } else {
        reasonEl.classList.add('hidden');
        submitBtn.disabled = false;
      }
    } catch (err) {
      showToast(err.message);
    }
  }

  function renderPreview(job) {
    const player = document.getElementById('preview-player');
    const empty = document.getElementById('preview-empty');
    const originBadge = document.getElementById('preview-origin-badge');
    const exportBtn = document.getElementById('btn-export-mp4');
    const metaEl = document.getElementById('preview-meta');

    if (!job || !job.assetId) {
      player.classList.add('hidden');
      player.removeAttribute('src');
      empty.classList.remove('hidden');
      originBadge.textContent = job ? `${job.status}` : 'Chưa chọn clip';
      originBadge.className = 'badge badge-muted';
      exportBtn.disabled = true;
      exportBtn.dataset.assetId = '';
      metaEl.textContent = job && job.errorMessage ? `Thông báo: ${job.errorMessage}` : '';
      return;
    }

    const asset = state.assets.find((a) => a.id === job.assetId);
    if (!asset) return;

    player.src = `https://assets.ultimate.local/${asset.relativePath}`;
    player.classList.remove('hidden');
    empty.classList.add('hidden');
    exportBtn.disabled = false;
    exportBtn.dataset.assetId = asset.id;

    if (job.originType === 'ApiGenerated') {
      originBadge.textContent = `Tạo qua API (${job.providerId} / ${job.modelId})`;
      originBadge.className = 'badge badge-ok';
    } else if (job.originType === 'ImportedHandoff') {
      originBadge.textContent = 'Nhập thủ công (Google Flow Handoff)';
      originBadge.className = 'badge badge-warn';
    } else {
      originBadge.textContent = 'Nhập thủ công (Local MP4)';
      originBadge.className = 'badge badge-muted';
    }

    metaEl.textContent = `Asset: ${asset.id} • ${(asset.sizeBytes / 1024).toFixed(1)} KB • SHA256: ${asset.sha256.slice(0, 12)}...`;
  }

  function renderJobs() {
    const container = document.getElementById('jobs-list');
    if (!state.jobs.length) {
      container.innerHTML = '<div class="meta-line">Chưa có tác vụ nào trong dự án này.</div>';
      renderPreview(null);
      return;
    }

    if (!selectedJobId || !state.jobs.some((j) => j.id === selectedJobId)) {
      selectedJobId = state.jobs[0].id;
    }

    container.innerHTML = state.jobs.map((j) => {
      const originText = j.originType === 'ApiGenerated' ? 'API' : 'IMPORTED';
      const badgeCls = j.status === 'Completed' ? 'badge-ok' : (j.status === 'Blocked' || j.status === 'Failed' ? 'badge-err' : 'badge-warn');
      const needsReconcile = j.status === 'UnknownSubmission' || j.status === 'Waiting' || j.status === 'Running';
      return `
        <div class="job-item ${j.id === selectedJobId ? 'selected' : ''}" data-job-id="${j.id}">
          <div class="row-between">
            <strong>[${originText}] ${j.providerId} / ${j.modelId}</strong>
            <span class="badge ${badgeCls}">${j.status}</span>
          </div>
          <div class="meta-line">${escapeHtml(j.prompt.slice(0, 110))}</div>
          ${j.errorMessage ? `<div class="meta-line">Lỗi: ${escapeHtml(j.errorMessage)}</div>` : ''}
          <div class="row-gap mt-sm">
            ${needsReconcile ? `<button class="btn btn-secondary btn-sm btn-reconcile" data-job-id="${j.id}">Đối soát</button>` : ''}
            ${(j.status === 'Failed' || j.status === 'Blocked') ? `<button class="btn btn-secondary btn-sm btn-fallback" data-provider="${j.providerId}" data-err="${j.errorCategory}">Gợi ý dự phòng</button>` : ''}
          </div>
        </div>
      `;
    }).join('');

    const currentJob = state.jobs.find((j) => j.id === selectedJobId);
    renderPreview(currentJob);
  }

  function renderAccountsAndBudget() {
    const accProvider = document.getElementById('acc-provider');
    accProvider.innerHTML = state.providers.map((p) => `<option value="${p.id}">${p.displayName}</option>`).join('');

    const accList = document.getElementById('accounts-list');
    accList.innerHTML = state.accounts.length
      ? state.accounts.map((a) => `
          <div class="list-item">
            <div class="row-between">
              <strong>${escapeHtml(a.label)}</strong>
              <span class="badge ${a.status === 'Ready' ? 'badge-ok' : 'badge-warn'}">${a.status}</span>
            </div>
            <div class="meta-line">${a.providerId} • ${a.authType} • ${escapeHtml(a.scopeNote || 'Không có ghi chú')}</div>
            <button class="btn btn-danger btn-sm mt-sm btn-del-account" data-acc-id="${a.id}">Xóa tài khoản</button>
          </div>
        `).join('')
      : '<div class="meta-line">Chưa có tài khoản nào được lưu.</div>';

    const b = state.budget;
    document.getElementById('budget-mode').value = b.mode;
    document.getElementById('budget-limit').value = b.approvedLimitUsd;
    document.getElementById('budget-allow-unknown').checked = b.allowUnknownCost;

    const ledgerEl = document.getElementById('ledger-list');
    ledgerEl.innerHTML = state.ledger.length
      ? state.ledger.map((l) => `
          <div class="list-item">
            <div class="row-between">
              <strong>${l.entryType}</strong>
              <span>$${Number(l.amount).toFixed(2)} ${l.unit}</span>
            </div>
            <div class="meta-line">${escapeHtml(l.note)}</div>
          </div>
        `).join('')
      : '<div class="meta-line">Chưa có giao dịch ngân sách nào.</div>';
  }

  function renderProjectsAndOverview() {
    const activeProj = state.projects.find((p) => p.id === state.activeProjectId);
    document.getElementById('active-project-pill').textContent = `Dự án: ${activeProj ? activeProj.name : '—'}`;
    document.getElementById('budget-summary-badge').textContent =
      `Ngân sách: $${Number(state.budget.availableUsd).toFixed(2)} (${state.budget.mode})`;

    const topSel = document.getElementById('topbar-project-select');
    topSel.innerHTML = state.projects.map((p) => `<option value="${p.id}">${escapeHtml(p.name)}</option>`).join('');
    topSel.value = state.activeProjectId;

    document.getElementById('projects-list').innerHTML = state.projects.map((p) => `
      <div class="list-item ${p.id === state.activeProjectId ? 'selected' : ''}" data-proj-id="${p.id}">
        <div class="row-between">
          <strong>${escapeHtml(p.name)}</strong>
          ${p.id === state.activeProjectId ? '<span class="badge badge-ok">Đang mở</span>' : ''}
        </div>
        <div class="meta-line">${escapeHtml(p.description || '')}</div>
      </div>
    `).join('');

    const apiCompleted = state.jobs.filter((j) => j.originType === 'ApiGenerated' && j.status === 'Completed').length;
    const importedCount = state.jobs.filter((j) => j.originType !== 'ApiGenerated').length;
    document.getElementById('overview-cards').innerHTML = `
      <div class="stat-card"><div class="meta-line">Providers trong Catalog</div><div class="stat-val">${state.providers.length}</div></div>
      <div class="stat-card"><div class="meta-line">Tài khoản đã lưu</div><div class="stat-val">${state.accounts.length}</div></div>
      <div class="stat-card"><div class="meta-line">Clip tạo qua API</div><div class="stat-val">${apiCompleted}</div></div>
      <div class="stat-card"><div class="meta-line">Clip nhập thủ công</div><div class="stat-val">${importedCount}</div></div>
    `;

    document.getElementById('settings-info').innerHTML = `
      <div><strong>Phiên bản:</strong> ${state.appVersion}</div>
      <div class="meta-line"><strong>Catalog Version:</strong> ${state.catalogVersion}</div>
      <div class="meta-line"><strong>Thư mục dữ liệu:</strong> ${escapeHtml(state.dataRoot)}</div>
    `;
    document.getElementById('logs-box').textContent = (state.logs || []).join('\n') || '(Chưa có log)';
  }

  function applyState(nextState) {
    state = nextState;
    window.__studioState = state;

    const provSel = document.getElementById('provider-select');
    const prevProv = provSel.value;
    provSel.innerHTML = state.providers.map((p) => `<option value="${p.id}">${p.displayName}</option>`).join('');
    if (state.providers.some((p) => p.id === prevProv)) provSel.value = prevProv;

    renderProjectsAndOverview();
    refreshModelAndAccountSelectors();
    renderJobs();
    renderAccountsAndBudget();
  }

  function escapeHtml(str) {
    return String(str || '').replace(/[&<>"']/g, (c) => ({
      '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
    }[c]));
  }

  // Event wiring
  document.querySelectorAll('.nav-item:not(.disabled)').forEach((btn) => {
    btn.addEventListener('click', () => setActiveView(btn.dataset.view));
  });

  document.getElementById('topbar-project-select').addEventListener('change', async (e) => {
    applyState(await sendIpc('project.select', { projectId: e.target.value }));
  });

  document.getElementById('provider-select').addEventListener('change', refreshModelAndAccountSelectors);
  document.getElementById('model-select').addEventListener('change', refreshModelParams);
  document.getElementById('account-select').addEventListener('change', updateEstimateAndGuard);
  document.getElementById('duration-select').addEventListener('change', updateEstimateAndGuard);
  document.getElementById('resolution-select').addEventListener('change', updateEstimateAndGuard);

  document.getElementById('btn-pick-image').addEventListener('click', async () => {
    const res = await sendIpc('image.pick_reference');
    if (!res.cancelled) {
      selectedImagePath = res.path;
      const note = document.getElementById('image-path-note');
      note.textContent = `Ảnh đầu vào: ${res.path}`;
      note.classList.remove('hidden');
    }
  });

  document.getElementById('btn-submit-api').addEventListener('click', async () => {
    try {
      const btn = document.getElementById('btn-submit-api');
      btn.disabled = true;
      showToast('Đang gửi job tới API...');
      const res = await sendIpc('job.submit_direct', {
        projectId: state.activeProjectId,
        providerId: document.getElementById('provider-select').value,
        modelId: document.getElementById('model-select').value,
        accountId: document.getElementById('account-select').value,
        prompt: document.getElementById('prompt-input').value,
        inputImagePath: selectedImagePath,
        durationSec: Number(document.getElementById('duration-select').value || 4),
        aspectRatio: document.getElementById('ratio-select').value || '16:9',
        resolution: document.getElementById('resolution-select').value || '720p',
        includeAudio: document.getElementById('audio-checkbox').checked
      });
      selectedJobId = res.job.id;
      applyState(res.state);
      showToast(`Job ${res.job.id}: ${res.job.status}`);
    } catch (err) {
      showToast(err.message);
      await updateEstimateAndGuard();
    }
  });

  document.getElementById('btn-open-flow').addEventListener('click', async () => {
    try {
      const pkg = await sendIpc('handoff.prepare', {
        providerId: 'google_flow_handoff',
        prompt: document.getElementById('prompt-input').value,
        aspectRatio: document.getElementById('ratio-select').value || '16:9',
        durationSec: Number(document.getElementById('duration-select').value || 4),
        resolution: document.getElementById('resolution-select').value || '720p'
      });
      const guide = document.getElementById('handoff-checklist');
      guide.innerHTML = `<strong>Hướng dẫn dự phòng Google Flow:</strong><br/>${pkg.checklist.map(escapeHtml).join('<br/>')}`;
      guide.classList.remove('hidden');
      if (pkg.formattedPrompt && navigator.clipboard) {
        navigator.clipboard.writeText(pkg.formattedPrompt).catch(() => {});
      }
      await sendIpc('handoff.open_url', { providerId: 'google_flow_handoff' });
      showToast('Đã mở Google Flow (dự phòng thủ công) và copy prompt nếu hỗ trợ.');
    } catch (err) {
      showToast(err.message);
    }
  });

  document.getElementById('btn-import-mp4').addEventListener('click', async () => {
    try {
      const res = await sendIpc('video.pick_import', {
        originType: 'ImportedHandoff',
        promptNote: document.getElementById('prompt-input').value,
        providerId: 'google_flow_handoff'
      });
      if (!res.cancelled) {
        selectedJobId = res.job.id;
        applyState(res.state);
        showToast('Đã nhập file MP4 thật (gán nhãn IMPORTED).');
      }
    } catch (err) {
      showToast(err.message);
    }
  });

  document.getElementById('btn-export-mp4').addEventListener('click', async (e) => {
    const assetId = e.target.dataset.assetId;
    if (!assetId) return;
    try {
      const res = await sendIpc('asset.export', { assetId });
      if (!res.cancelled) showToast(`Đã xuất MP4 tới: ${res.exportedPath}`);
    } catch (err) {
      showToast(err.message);
    }
  });

  document.getElementById('jobs-list').addEventListener('click', async (e) => {
    const recBtn = e.target.closest('.btn-reconcile');
    if (recBtn) {
      e.stopPropagation();
      try {
        const res = await sendIpc('job.reconcile', { jobId: recBtn.dataset.jobId });
        applyState(res.state);
        showToast(`Đối soát xong: ${res.job.status}`);
      } catch (err) { showToast(err.message); }
      return;
    }

    const fbBtn = e.target.closest('.btn-fallback');
    if (fbBtn) {
      e.stopPropagation();
      const recs = await sendIpc('job.fallback_recommendations', {
        providerId: fbBtn.dataset.provider,
        errorCategory: fbBtn.dataset.err
      });
      const box = document.getElementById('fallback-box');
      box.innerHTML = `<strong>Phương án xử lý / dự phòng:</strong>` + recs.map((r) =>
        `<div class="meta-line">• <strong>${escapeHtml(r.title)}</strong>: ${escapeHtml(r.description)}</div>`).join('');
      box.classList.remove('hidden');
      return;
    }

    const item = e.target.closest('.job-item');
    if (item) {
      selectedJobId = item.dataset.jobId;
      renderJobs();
    }
  });

  document.getElementById('btn-refresh-state').addEventListener('click', async () => {
    applyState(await sendIpc('bootstrap.state'));
  });

  document.getElementById('btn-save-account').addEventListener('click', async () => {
    try {
      const next = await sendIpc('account.save', {
        providerId: document.getElementById('acc-provider').value,
        label: document.getElementById('acc-label').value,
        authType: document.getElementById('acc-auth-type').value,
        secret: document.getElementById('acc-secret').value,
        scopeNote: document.getElementById('acc-scope').value
      });
      document.getElementById('acc-secret').value = '';
      applyState(next);
      showToast('Đã lưu tài khoản (secret mã hóa DPAPI).');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-check-health').addEventListener('click', async () => {
    try {
      const res = await sendIpc('provider.health', { providerId: document.getElementById('acc-provider').value });
      document.getElementById('health-result').textContent = `${res.statusLabel}: ${res.detail}`;
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('accounts-list').addEventListener('click', async (e) => {
    const delBtn = e.target.closest('.btn-del-account');
    if (!delBtn) return;
    applyState(await sendIpc('account.delete', { accountId: delBtn.dataset.accId }));
    showToast('Đã xóa tài khoản.');
  });

  document.getElementById('btn-save-budget').addEventListener('click', async () => {
    try {
      const next = await sendIpc('budget.update', {
        projectId: state.activeProjectId,
        mode: document.getElementById('budget-mode').value,
        approvedLimitUsd: Number(document.getElementById('budget-limit').value || 0),
        allowUnknownCost: document.getElementById('budget-allow-unknown').checked
      });
      applyState(next);
      showToast('Đã cập nhật chính sách Credit Guard.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-create-project').addEventListener('click', async () => {
    try {
      const next = await sendIpc('project.create', {
        name: document.getElementById('new-project-name').value,
        description: document.getElementById('new-project-desc').value
      });
      document.getElementById('new-project-name').value = '';
      document.getElementById('new-project-desc').value = '';
      applyState(next);
      setActiveView('video-pro');
      showToast('Đã tạo và chuyển sang dự án mới.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('projects-list').addEventListener('click', async (e) => {
    const item = e.target.closest('.list-item');
    if (!item || !item.dataset.projId) return;
    applyState(await sendIpc('project.select', { projectId: item.dataset.projId }));
    setActiveView('video-pro');
  });

  // Boot
  sendIpc('bootstrap.state').then(applyState).catch((err) => showToast(err.message));
})();
