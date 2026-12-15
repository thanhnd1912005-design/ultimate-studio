(() => {
  const pending = new Map();
  let seq = 0;
  let state = null;
  let selectedImagePath = null;
  let selectedLastFramePath = null;
  let selectedJobId = null;
  let currentHandoffBundle = null;
  let activeViewId = 'video-pro';
  const MAX_LIST_ITEMS = 40;
  const dirtyViews = new Set(['creator', 'overview', 'projects', 'model-center', 'ai-director', 'image-studio', 'video-pro', 'voice-studio', 'auto-editor', 'accounts', 'settings']);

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
    showToast._timer = setTimeout(() => el.classList.add('hidden'), 4200);
  }

  function unloadMediaElement(el, isImg = false) {
    if (!el) return;
    if (!isImg && typeof el.pause === 'function') {
      try { el.pause(); } catch {}
    }
    if (el.hasAttribute('src')) {
      el.removeAttribute('src');
      if (!isImg && typeof el.load === 'function') {
        try { el.load(); } catch {}
      }
    }
  }

  function releaseInactiveMedia(exceptViewId) {
    if (exceptViewId !== 'creator') unloadMediaElement(document.getElementById('creator-final-player'));
    if (exceptViewId !== 'video-pro') unloadMediaElement(document.getElementById('preview-player'));
    if (exceptViewId !== 'auto-editor') unloadMediaElement(document.getElementById('editor-preview-player'));
    if (exceptViewId !== 'voice-studio') unloadMediaElement(document.getElementById('audio-preview-player'));
    if (exceptViewId !== 'image-studio') unloadMediaElement(document.getElementById('img-preview'), true);
  }

  function renderViewIfNeeded(viewId, force = false) {
    if (!state) return;
    if (!force && !dirtyViews.has(viewId)) return;
    dirtyViews.delete(viewId);

    switch (viewId) {
      case 'creator':
        renderCreatorView();
        break;
      case 'overview':
      case 'projects':
      case 'settings':
        renderProjectsAndOverview();
        break;
      case 'model-center':
        renderModelCenter();
        break;
      case 'ai-director':
        renderAiDirector();
        break;
      case 'image-studio':
        renderImageStudio();
        break;
      case 'voice-studio':
        renderVoiceStudio();
        break;
      case 'auto-editor':
        renderAutoEditor();
        break;
      case 'accounts':
        renderAccountsAndBudget();
        break;
      case 'video-pro':
        refreshModelAndAccountSelectors();
        renderJobs();
        break;
    }
  }

  function setActiveView(viewId) {
    activeViewId = viewId;
    releaseInactiveMedia(viewId);
    document.querySelectorAll('.nav-item').forEach((b) => {
      b.classList.toggle('active', b.dataset.view === viewId);
    });
    document.querySelectorAll('.view').forEach((v) => {
      v.classList.toggle('active', v.id === `view-${viewId}`);
    });
    const titles = {
      'creator': 'Sản xuất Video (Creator & Template)',
      'overview': 'Tổng quan Ultimate Studio',
      'projects': 'Quản lý dự án',
      'model-center': 'AI Model Center — Quản lý Model & Routing',
      'ai-director': 'AI Director — Kịch bản & Phân cảnh',
      'image-studio': 'Tạo ảnh & Nhân vật (Storyboard)',
      'video-pro': 'Video PRO — Tạo & Nhập clip',
      'voice-studio': 'Voice Studio — Giọng AI (TTS)',
      'auto-editor': 'Auto Editor — Ghép & Xuất MP4 (FFmpeg)',
      'accounts': 'Multi-Account & Smart Credit Guard',
      'settings': 'Cài đặt & Log hệ thống'
    };
    document.getElementById('view-title').textContent = titles[viewId] || 'Ultimate Studio';
    renderViewIfNeeded(viewId);
  }

  function escapeHtml(str) {
    return String(str || '').replace(/[&<>"']/g, (c) => ({
      '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
    }[c]));
  }

  function statusBadgeClass(status) {
    if (status === 'Available' || status === 'Completed' || status === 'Ready' || status === 'AdapterSupported') return 'badge-ok';
    if (status === 'Blocked' || status === 'Failed' || status === 'Deprecated' || status === 'QuotaExhausted') return 'badge-err';
    return 'badge-warn';
  }

  function expandTaskGroupFilter(task) {
    if (!task) return null;
    if (task === 'ScriptPrompt' || task === 'AiDirector') return new Set(['ScriptPrompt', 'AiDirector']);
    if (task === 'ImageStoryboard' || task === 'ImageGeneration' || task === 'CharacterDesign') return new Set(['ImageStoryboard', 'ImageGeneration', 'CharacterDesign']);
    if (task === 'VoiceTts' || task === 'VoiceGeneration') return new Set(['VoiceTts', 'VoiceGeneration']);
    if (task === 'LocalEditing' || task === 'PostProduction') return new Set(['LocalEditing', 'PostProduction']);
    return new Set([task]);
  }

  // ---- VIDEO PRO ----
  function getVideoProviders() {
    const videoModelProviders = new Set(
      state.models.filter((m) => m.taskType === 'VideoGeneration' && m.isEnabled).map((m) => m.providerId)
    );
    return state.providers.filter((p) => videoModelProviders.has(p.id));
  }

  function getSelectedProvider() {
    const pid = document.getElementById('provider-select').value;
    return state.providers.find((p) => p.id === pid) || getVideoProviders()[0];
  }

  function getSelectedModel() {
    const pid = document.getElementById('provider-select').value;
    const mid = document.getElementById('model-select').value;
    return state.models.find((m) => m.providerId === pid && m.id === mid);
  }

  function refreshModelAndAccountSelectors() {
    const provider = getSelectedProvider();
    if (!provider) return;

    document.getElementById('provider-mode-badge').textContent = provider.integrationMode === 'HandoffOnly'
      ? 'Chế độ: Handoff thủ công (không có public API — chỉ dùng dự phòng)'
      : `Chế độ: Direct API (${provider.baseUrl})`;

    const models = state.models.filter((m) => m.providerId === provider.id && m.taskType === 'VideoGeneration' && m.isEnabled);
    const modelSel = document.getElementById('model-select');
    const prevModel = modelSel.value;
    modelSel.innerHTML = models.map((m) => `<option value="${m.id}">${escapeHtml(m.displayName)} [${m.runtimeStatus}]</option>`).join('');
    if (models.some((m) => m.id === prevModel)) modelSel.value = prevModel;

    const accounts = state.accounts.filter((a) => a.providerId === provider.id);
    const accSel = document.getElementById('account-select');
    accSel.innerHTML = accounts.length
      ? accounts.map((a) => `<option value="${a.id}">${escapeHtml(a.label)} (${a.status})</option>`).join('')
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

    durSel.innerHTML = (model.supportedDurationsSec.length ? model.supportedDurationsSec : [4]).map((d) => `<option value="${d}">${d} giây</option>`).join('');
    ratSel.innerHTML = (model.supportedRatios.length ? model.supportedRatios : ['16:9']).map((r) => `<option value="${r}">${r}</option>`).join('');
    resSel.innerHTML = (model.supportedResolutions.length ? model.supportedResolutions : ['720p']).map((r) => `<option value="${r}">${r}</option>`).join('');

    document.getElementById('btn-pick-image').disabled = !model.supportsI2V;
    document.getElementById('btn-pick-last-frame').disabled = !model.supportsFirstLastFrame;
    document.getElementById('audio-checkbox').disabled = !model.supportsAudio;
    if (!model.supportsAudio) document.getElementById('audio-checkbox').checked = false;

    const caps = [
      model.supportsT2V ? 'T2V' : null,
      model.supportsI2V ? 'I2V' : null,
      model.supportsFirstLastFrame ? 'First/Last Frame' : null,
      model.supportsReferenceToVideo ? 'Ref2V' : null,
      model.supportsAudio ? 'Native Audio' : null
    ].filter(Boolean).join(' + ');

    document.getElementById('model-capability-line').textContent =
      `Capabilities: ${caps || 'Manual'} • Chi phí: ${model.costSource} • ${model.quotaScope}`;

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
        ? `Ước tính: $${Number(est.amount).toFixed(2)} ${est.unit} (${est.costSource})`
        : `Ước tính: UNKNOWN (${est.costSource})`;

      const b = state.budget;
      document.getElementById('budget-detail-line').textContent =
        `Chính sách: ${b.mode} | Duyệt trả phí: $${Number(b.approvedLimitUsd).toFixed(2)} | Khả dụng: $${Number(b.availableUsd).toFixed(2)}`;

      const isFreeAllowed = est.costSource === 'FreeQuota' || est.costSource === 'Local' || est.costSource === 'Handoff';
      let blockReason = '';
      if (provider.integrationMode === 'HandoffOnly') {
        blockReason = 'Provider này chỉ hỗ trợ Handoff thủ công + Import MP4.';
      } else if (!account) {
        blockReason = 'Chưa có tài khoản cho provider này. Hãy thêm API key trong mục Tài khoản & Credit.';
      } else if (account.status !== 'Ready') {
        blockReason = `Tài khoản '${account.label}' đang ở trạng thái ${account.status}.`;
      } else if (!isFreeAllowed && (b.mode === 'Free' || Number(b.approvedLimitUsd) <= 0)) {
        blockReason = 'Ngân sách trả phí đang là $0.00 (FREE). Cập nhật hạn mức trong Tài khoản & Credit trước khi gửi API trả phí.';
      } else if (!isFreeAllowed && est.amount != null && Number(est.amount) > Number(b.availableUsd)) {
        blockReason = `Chi phí ước tính ($${Number(est.amount).toFixed(2)}) vượt ngân sách khả dụng ($${Number(b.availableUsd).toFixed(2)}).`;
      } else if (!isFreeAllowed && est.amount == null && !b.allowUnknownCost) {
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
      unloadMediaElement(player);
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
      container.innerHTML = '<div class="meta-line">Chưa có tác vụ video nào trong dự án này.</div>';
      renderPreview(null);
      return;
    }

    if (!selectedJobId || !state.jobs.some((j) => j.id === selectedJobId)) {
      selectedJobId = state.jobs[0].id;
    }

    const visibleJobs = state.jobs.slice(0, MAX_LIST_ITEMS);
    container.innerHTML = visibleJobs.map((j) => {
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

    renderPreview(state.jobs.find((j) => j.id === selectedJobId));
  }

  // ---- AI MODEL CENTER ----
  function renderModelCenter() {
    document.getElementById('mc-provider').innerHTML = state.providers
      .map((p) => `<option value="${p.id}">${escapeHtml(p.displayName)}</option>`).join('');

    const rtTask = document.getElementById('rt-task').value;
    const rtSet = expandTaskGroupFilter(rtTask);
    const stageModels = state.models.filter((m) => (!rtSet || rtSet.has(m.taskType)) && m.adapterSupported !== false);
    const optHtml = stageModels.map((m) => `<option value="${m.providerId}::${m.id}">${escapeHtml(m.displayName)} (${m.providerId})</option>`).join('');
    document.getElementById('rt-primary').innerHTML = optHtml || '<option value="">(Không có model khả dụng)</option>';
    document.getElementById('rt-fallback').innerHTML = '<option value="">(Không chọn)</option>' + optHtml;

    const existingRoute = (state.routings || []).find((r) => r.taskType === rtTask);
    if (existingRoute) {
      document.getElementById('rt-primary').value = `${existingRoute.primaryProviderId}::${existingRoute.primaryModelId}`;
      if (existingRoute.fallbackProviderId && existingRoute.fallbackModelId) {
        document.getElementById('rt-fallback').value = `${existingRoute.fallbackProviderId}::${existingRoute.fallbackModelId}`;
      }
    }

    const filterTask = document.getElementById('mc-filter-task').value;
    const filterSet = expandTaskGroupFilter(filterTask);
    const filtered = state.models.filter((m) => !filterSet || filterSet.has(m.taskType));
    document.getElementById('models-list').innerHTML = filtered.map((m) => {
      const adapterBadge = m.adapterSupported !== false
        ? '<span class="badge badge-ok">ADAPTER_SUPPORTED</span>'
        : '<span class="badge badge-err">NOT_IMPLEMENTED</span>';
      const channelText = m.requiredChannel || 'OtherProvider';
      const priceText = m.estimatedUnitPrice != null ? `${m.estimatedUnitPrice} ${m.pricingUnit}` : m.pricingUnit;
      const tokenText = (m.inputTokenLimit > 0 || m.outputTokenLimit > 0) ? ` • Limit: ${(m.inputTokenLimit / 1024).toFixed(0)}k in / ${(m.outputTokenLimit / 1024).toFixed(0)}k out` : '';
      return `
      <div class="list-item">
        <div class="row-between">
          <strong>${escapeHtml(m.displayName)} <code>${escapeHtml(m.id)}</code></strong>
          <div class="row-gap">
            <span class="badge badge-muted">${m.taskType}</span>
            <span class="badge badge-muted">${escapeHtml(channelText)}</span>
            ${adapterBadge}
            <span class="badge ${m.costSource === 'FreeQuota' || m.costSource === 'Local' ? 'badge-ok' : 'badge-warn'}">${m.costSource}</span>
            <span class="badge ${statusBadgeClass(m.runtimeStatus)}">${m.runtimeStatus}</span>
          </div>
        </div>
        <div class="meta-line">Provider: ${m.providerId} • Chi phí: ${escapeHtml(String(priceText))}${tokenText} • Tiếng Việt: ${m.supportsVietnamese ? 'Có' : 'Hạn chế'} • Xác minh: ${escapeHtml(m.lastVerified || '—')}</div>
        <div class="meta-line">${escapeHtml(m.rateLimitSummary || m.quotaScope)} ${m.isDefaultForTask ? '• ⭐ Mặc định' : ''}</div>
        <div class="row-gap mt-sm">
          <button class="btn btn-secondary btn-sm btn-mc-test" data-pid="${m.providerId}" data-mid="${m.id}" ${m.adapterSupported === false ? 'disabled title="Chưa triển khai adapter (P1/P2)"' : ''}>Kiểm tra kết nối</button>
          <button class="btn btn-secondary btn-sm btn-mc-toggle" data-pid="${m.providerId}" data-mid="${m.id}" data-en="${!m.isEnabled}">${m.isEnabled ? 'Tắt' : 'Bật'}</button>
          <button class="btn btn-secondary btn-sm btn-mc-default" data-pid="${m.providerId}" data-mid="${m.id}" ${m.adapterSupported === false ? 'disabled' : ''}>Đặt mặc định</button>
          <button class="btn btn-danger btn-sm btn-mc-delete" data-pid="${m.providerId}" data-mid="${m.id}">Xóa</button>
        </div>
      </div>
    `;
    }).join('');
  }

  // ---- AI DIRECTOR, IMAGE STUDIO, VOICE STUDIO, AUTO EDITOR ----
  function populateStageSelectors(taskType, modelSelectId, accountSelectId) {
    const taskSet = expandTaskGroupFilter(taskType);
    const models = state.models.filter((m) => (!taskSet || taskSet.has(m.taskType)) && m.adapterSupported !== false && m.isEnabled && m.runtimeStatus !== 'Deprecated');
    const modelSel = document.getElementById(modelSelectId);
    const prevM = modelSel.value;
    modelSel.innerHTML = models.map((m) => `<option value="${m.providerId}::${m.id}">${escapeHtml(m.displayName)} [${m.costSource} / ${m.runtimeStatus}]</option>`).join('');
    if (prevM && Array.from(modelSel.options).some((o) => o.value === prevM)) modelSel.value = prevM;

    const chosen = modelSel.value ? modelSel.value.split('::')[0] : '';
    const accounts = state.accounts.filter((a) => !chosen || a.providerId === chosen);
    const accSel = document.getElementById(accountSelectId);
    accSel.innerHTML = accounts.length
      ? accounts.map((a) => `<option value="${a.id}">${escapeHtml(a.label)} (${a.status})</option>`).join('')
      : '<option value="">(Chưa có tài khoản cho provider này)</option>';
  }

  function renderAiDirector() {
    populateStageSelectors('ScriptPrompt', 'dir-model', 'dir-account');
    const scenesEl = document.getElementById('scenes-list');
    const scenes = state.scenes || [];
    scenesEl.innerHTML = scenes.length
      ? scenes.map((s, idx) => `
          <div class="list-item scene-card" data-scene-id="${s.id}">
            <div class="row-between">
              <strong>Cảnh ${s.sceneIndex}: ${escapeHtml(s.title)}</strong>
              <span class="badge badge-muted">${s.durationSec}s • ${escapeHtml(s.speaker)}</span>
            </div>
            <label class="field-label">Visual Prompt</label>
            <textarea class="input textarea scene-vp" rows="2">${escapeHtml(s.visualPrompt)}</textarea>
            <label class="field-label">Lời thoại</label>
            <input class="input scene-dlg" value="${escapeHtml(s.dialogue)}" />
            <div class="row-gap mt-sm">
              <button class="btn btn-secondary btn-sm btn-send-to-img" data-idx="${idx}">Gửi sang Tạo ảnh</button>
              <button class="btn btn-secondary btn-sm btn-send-to-vid" data-idx="${idx}">Gửi sang Video PRO</button>
              <button class="btn btn-secondary btn-sm btn-send-to-tts" data-idx="${idx}">Gửi sang Giọng AI</button>
            </div>
          </div>
        `).join('')
      : '<div class="meta-line">Chưa có kịch bản. Nhập ý tưởng bên trái để Gemini Flash-Lite tạo phân cảnh.</div>';
  }

  function renderImageStudio() {
    populateStageSelectors('ImageStoryboard', 'img-model', 'img-account');
    const selectedVal = document.getElementById('img-model').value;
    const [pid, mid] = selectedVal ? selectedVal.split('::') : ['', ''];
    const model = state.models.find((m) => m.providerId === pid && m.id === mid);
    const seedEl = document.getElementById('img-seed');
    seedEl.disabled = !(model && model.supportsSeed);
    if (seedEl.disabled) seedEl.value = '';
    document.getElementById('img-model-note').textContent = model
      ? `${model.quotaScope} (${model.costSource})`
      : '';

    const chars = state.characters || [];
    document.getElementById('characters-list').innerHTML = chars.length
      ? chars.map((c, idx) => `
          <div class="list-item">
            <div class="row-between">
              <strong>${escapeHtml(c.name)}</strong>
              <span class="badge badge-muted">Voice: ${escapeHtml(c.voiceName)}</span>
            </div>
            <div class="meta-line">${escapeHtml(c.role)} • ${escapeHtml(c.appearanceDescription)} • ${escapeHtml(c.outfitDescription)}</div>
            <div class="row-gap mt-sm">
              <button class="btn btn-secondary btn-sm btn-use-char" data-idx="${idx}">Chèn vào Prompt</button>
              <button class="btn btn-danger btn-sm btn-del-char" data-id="${c.id}">Xóa</button>
            </div>
          </div>
        `).join('')
      : '<div class="meta-line">Chưa có Character Profile nào.</div>';

    const images = (state.assets || []).filter((a) => a.mimeType.startsWith('image/'));
    const imgEl = document.getElementById('img-preview');
    const emptyEl = document.getElementById('img-empty');
    if (images.length) {
      imgEl.src = `https://assets.ultimate.local/${images[0].relativePath}`;
      imgEl.classList.remove('hidden');
      emptyEl.classList.add('hidden');
    } else {
      imgEl.classList.add('hidden');
      unloadMediaElement(imgEl, true);
      emptyEl.classList.remove('hidden');
    }

    document.getElementById('images-list').innerHTML = images.slice(0, MAX_LIST_ITEMS).map((a) => `
      <div class="list-item">
        <div class="row-between">
          <strong>${a.id}</strong>
          <span class="badge badge-ok">${a.mimeType}</span>
        </div>
        <div class="meta-line">${(a.sizeBytes / 1024).toFixed(1)} KB • ${a.relativePath}</div>
        <div class="row-gap mt-sm">
          <button class="btn btn-secondary btn-sm btn-preview-img" data-rel="${a.relativePath}">Xem ảnh</button>
          <button class="btn btn-secondary btn-sm btn-use-i2v" data-path="${escapeHtml(a.fullPath)}">Dùng làm ảnh đầu I2V</button>
        </div>
      </div>
    `).join('');
  }

  function renderVoiceStudio() {
    populateStageSelectors('VoiceTts', 'tts-model', 'tts-account');
    const selectedVal = document.getElementById('tts-model').value;
    const [pid, mid] = selectedVal ? selectedVal.split('::') : ['', ''];
    const model = state.models.find((m) => m.providerId === pid && m.id === mid);
    const voices = (model && model.availableVoices && model.availableVoices.length) ? model.availableVoices : ['Kore', 'Puck', 'Fenrir'];
    document.getElementById('tts-voice').innerHTML = voices.map((v) => `<option value="${v}">${v}</option>`).join('');

    const audios = (state.assets || []).filter((a) => a.mimeType.startsWith('audio/'));
    const player = document.getElementById('audio-preview-player');
    const empty = document.getElementById('audio-empty');
    if (audios.length) {
      player.src = `https://assets.ultimate.local/${audios[0].relativePath}`;
      player.classList.remove('hidden');
      empty.classList.add('hidden');
    } else {
      player.classList.add('hidden');
      unloadMediaElement(player);
      empty.classList.remove('hidden');
    }

    document.getElementById('audios-list').innerHTML = audios.slice(0, MAX_LIST_ITEMS).map((a) => `
      <div class="list-item">
        <div class="row-between">
          <strong>${a.id}</strong>
          <span class="badge badge-ok">${a.mimeType}</span>
        </div>
        <div class="meta-line">${(a.sizeBytes / 1024).toFixed(1)} KB</div>
        <button class="btn btn-secondary btn-sm mt-sm btn-play-audio" data-rel="${a.relativePath}">Nghe thử</button>
      </div>
    `).join('');
  }

  function renderAutoEditor() {
    const ff = state.ffmpeg || { available: false, info: 'Chưa kiểm tra', encoders: [] };
    const banner = document.getElementById('ffmpeg-status-banner');
    banner.textContent = ff.available
      ? `FFmpeg sẵn sàng: ${ff.info}`
      : `FFmpeg chưa khả dụng: ${ff.info}`;
    banner.className = ff.available ? 'alert-ok' : 'alert-warn';

    const detail = document.getElementById('ffmpeg-detail-line');
    detail.textContent = ff.available
      ? `FFmpeg: ${ff.ffmpegPath || 'PATH'} | FFprobe: ${ff.ffprobeAvailable ? (ff.ffprobePath || 'PATH') : 'Chưa có'} | Encoders: ${(ff.encoders || []).join(', ')}`
      : (ff.installGuide || '');

    const videos = (state.assets || []).filter((a) => a.mimeType.startsWith('video/'));
    const audios = (state.assets || []).filter((a) => a.mimeType.startsWith('audio/'));

    document.getElementById('editor-video-picks').innerHTML = videos.length
      ? videos.map((v) => `
          <label class="checkbox-row list-item">
            <input type="checkbox" class="ed-vid-check" value="${v.id}" checked />
            <span>[${v.originType}] ${v.id} (${(v.sizeBytes / 1024).toFixed(1)} KB)</span>
          </label>
        `).join('')
      : '<div class="meta-line">Chưa có clip video nào trong dự án.</div>';

    document.getElementById('editor-audio-picks').innerHTML = audios.length
      ? audios.map((a) => `
          <label class="checkbox-row list-item">
            <input type="checkbox" class="ed-aud-check" value="${a.id}" />
            <span>${a.id} (${(a.sizeBytes / 1024).toFixed(1)} KB)</span>
          </label>
        `).join('')
      : '<div class="meta-line">Chưa có audio TTS nào.</div>';

    const bgmSel = document.getElementById('editor-bgm-select');
    const prevBgm = bgmSel.value;
    bgmSel.innerHTML = '<option value="">(Không dùng nhạc nền)</option>' +
      audios.map((a) => `<option value="${a.id}">${a.id} (${(a.sizeBytes / 1024).toFixed(1)} KB)</option>`).join('');
    if (prevBgm) bgmSel.value = prevBgm;

    const edited = videos.filter((v) => v.originType === 'LocalEdited');
    const player = document.getElementById('editor-preview-player');
    const empty = document.getElementById('editor-empty');
    if (edited.length) {
      player.src = `https://assets.ultimate.local/${edited[0].relativePath}`;
      player.classList.remove('hidden');
      empty.classList.add('hidden');
    } else {
      player.classList.add('hidden');
      unloadMediaElement(player);
      empty.classList.remove('hidden');
    }

    document.getElementById('edited-assets-list').innerHTML = edited.map((e) => `
      <div class="list-item">
        <div class="row-between"><strong>${e.id}</strong><span class="badge badge-ok">MP4 Thành phẩm</span></div>
        <div class="meta-line">${(e.sizeBytes / 1024).toFixed(1)} KB • ${e.relativePath}</div>
        <div class="row-gap mt-sm">
          <button class="btn btn-secondary btn-sm btn-probe-edited" data-asset-id="${e.id}">Kiểm tra FFprobe</button>
          <button class="btn btn-secondary btn-sm btn-export-edited" data-asset-id="${e.id}">Lưu / Xuất MP4...</button>
        </div>
      </div>
    `).join('');
  }

  function updateAccountKeyGuide() {
    const pid = document.getElementById('acc-provider').value;
    const guides = {
      google_ai_studio_text: 'Miễn phí ($0, không cần thẻ): Lấy API Key tại https://aistudio.google.com/apikey (15 RPM, 500 RPD cho gemini-3.1-flash-lite).',
      google_ai_studio_tts: 'Miễn phí ($0, không cần thẻ): Dùng chung API Key từ https://aistudio.google.com/apikey (hỗ trợ tiếng Việt; giới hạn RPD chặt nên gộp đoạn).',
      cloudflare_workers_ai: 'Miễn phí 10,000 Neurons/ngày (không cần thẻ): Lấy API Token (quyền Workers AI Read/Edit) tại https://dash.cloudflare.com/profile/api-tokens và điền Account ID vào ô Phạm vi.',
      gemini_omni: 'Trả phí (Paid Tier): Cần Gemini API Key đã bật Billing tại https://aistudio.google.com/apikey (~$0.10/giây ở 720p).',
      vertex_veo: 'Trả phí / Trial $300 GCP: Tạo Project + bật Billing tại https://console.cloud.google.com/ rồi nhập JSON {"projectId","location","accessToken"}.',
      minimax_hailuo: 'Trả phí Pay-As-You-Go: Tạo API Key tại https://platform.minimax.io (~$0.06–$0.13/giây).',
      kling_ai: 'Trả phí Resource Pack: Tạo API Key tại https://kling.ai/dev/api-key (endpoint api-singapore.klingai.com).',
      google_flow_handoff: 'Dự phòng thủ công (không có API): Đăng nhập web tại https://labs.google/fx/tools/flow và nhập MP4 thủ công.',
      ffmpeg_local: 'Công cụ local ($0): Không cần API key; cài ffmpeg.exe vào %LOCALAPPDATA%\\UltimateStudio\\tools\\ffmpeg\\.'
    };
    const accChannelSel = document.getElementById('acc-channel');
    if (accChannelSel) {
      if (pid.includes('flow')) accChannelSel.value = 'GoogleFlowSubscription';
      else if (pid.includes('vertex')) accChannelSel.value = 'GoogleCloudVertexAi';
      else if (pid.includes('google_ai_studio') || pid.includes('gemini')) accChannelSel.value = 'GoogleAiStudioApi';
      else if (pid.includes('ffmpeg')) accChannelSel.value = 'LocalTool';
      else accChannelSel.value = 'OtherProvider';
    }
    const allowedModels = state.models.filter((m) => m.providerId === pid && m.isEnabled && m.adapterSupported !== false);
    const modelText = allowedModels.map((m) => `${m.displayName} [${m.costSource}]`).join(', ');
    document.getElementById('acc-key-guide').innerHTML =
      `<strong>Hướng dẫn lấy key chính thức:</strong> ${escapeHtml(guides[pid] || 'Xem tài liệu chính thức của provider.')}<br/><strong>Model hỗ trợ:</strong> ${escapeHtml(modelText || 'Chưa có adapter hoạt động')}`;
  }

  function renderCostEstimateOptions(est) {
    const box = document.getElementById('project-cost-options');
    if (!box || !est) return;
    box.innerHTML = `<div class="alert-warn">${escapeHtml(est.warningMessage)}</div>` +
      (est.options || []).map((o) => `
        <div class="list-item">
          <div class="row-between">
            <strong>${escapeHtml(o.tierName)}</strong>
            <span class="badge ${o.isAllowedUnderCurrentBudget ? 'badge-ok' : 'badge-err'}">
              ${o.estimatedApiUsd != null ? `$${Number(o.estimatedApiUsd).toFixed(2)} USD` : 'N/A'}
            </span>
          </div>
          <div class="meta-line">${escapeHtml(o.description)}</div>
          <div class="meta-line">Script: ${escapeHtml(o.scriptEstimate)} • Image: ${escapeHtml(o.imageEstimate)}</div>
          <div class="meta-line">Voice: ${escapeHtml(o.voiceEstimate)} • Video: ${escapeHtml(o.videoEstimate)}</div>
          <div class="meta-line"><strong>Đơn vị:</strong> ${escapeHtml(o.unitBreakdown)}${o.flowCreditsEstimate ? ` • ${escapeHtml(o.flowCreditsEstimate)}` : ''}</div>
          ${o.blockOrWarningNote ? `<div class="meta-line">⚠ ${escapeHtml(o.blockOrWarningNote)}</div>` : ''}
        </div>
      `).join('');
  }

  function renderAccountsAndBudget() {
    const readyGemini = (state.accounts || []).filter((a) => a.status === 'Ready' && a.providerId.startsWith('google_ai_studio'));
    const gemBadge = document.getElementById('gemini-ready-badge');
    if (gemBadge) {
      gemBadge.textContent = readyGemini.length >= 2 ? 'GEMINI SẴN SÀNG' : (readyGemini.length === 1 ? 'CẦN THÊM TTS/KEY' : 'CHƯA CẤU HÌNH');
      gemBadge.className = `badge ${readyGemini.length >= 2 ? 'badge-ok' : 'badge-warn'}`;
    }

    const usageBox = document.getElementById('gemini-usage-stats');
    if (usageBox) {
      const stats = state.usageStats || [];
      if (stats.length) {
        const totalReq = stats.reduce((s, x) => s + (x.requestCount || 0), 0);
        const totalHit = stats.reduce((s, x) => s + (x.cacheHitCount || 0), 0);
        const totalIn = stats.reduce((s, x) => s + (x.promptTokens || 0), 0);
        const totalOut = stats.reduce((s, x) => s + (x.outputTokens || 0), 0);
        usageBox.innerHTML =
          `Thống kê thật: <strong>${totalReq}</strong> API calls • <strong>${totalHit}</strong> Cache Hits (0 token) • ` +
          `Tokens: ${totalIn.toLocaleString()} in / ${totalOut.toLocaleString()} out`;
      } else {
        usageBox.textContent = 'Chưa phát sinh API call nào hôm nay (0 tokens • Cache đang bật).';
      }
    }

    const accProv = document.getElementById('acc-provider');
    const prevAccProv = accProv.value;
    accProv.innerHTML = state.providers
      .map((p) => `<option value="${p.id}">${escapeHtml(p.displayName)}</option>`).join('');
    if (prevAccProv && state.providers.some((p) => p.id === prevAccProv)) accProv.value = prevAccProv;
    updateAccountKeyGuide();

    const accList = document.getElementById('accounts-list');
    accList.innerHTML = state.accounts.length
      ? state.accounts.map((a) => {
          const isGoogleApi = a.channelType === 'GoogleAiStudioApi' || a.providerId.includes('google_ai_studio') || a.providerId.includes('gemini');
          const syncText = a.lastSyncedAt ? `Đồng bộ: ${new Date(a.lastSyncedAt).toLocaleString('vi-VN')}` : 'Chưa đồng bộ /v1beta/models';
          return `
          <div class="list-item">
            <div class="row-between">
              <strong>${escapeHtml(a.label)}</strong>
              <div class="row-gap">
                <span class="badge badge-muted">${escapeHtml(a.channelType || 'OtherProvider')}</span>
                <span class="badge ${statusBadgeClass(a.status)}">${a.status}</span>
              </div>
            </div>
            <div class="meta-line">${a.providerId} • ${a.authType}${a.externalProjectId ? ` • Project/Gói: ${escapeHtml(a.externalProjectId)}` : ''} • ${escapeHtml(a.scopeNote || 'Không có ghi chú')}</div>
            <div class="meta-line">${escapeHtml(syncText)}</div>
            <div class="row-gap mt-sm">
              ${isGoogleApi ? `<button class="btn btn-secondary btn-sm btn-discover-account" data-acc-id="${a.id}">Đồng bộ model</button>` : ''}
              <button class="btn btn-secondary btn-sm btn-toggle-account" data-acc-id="${a.id}">${a.status === 'Disabled' ? 'Kích hoạt' : 'Tạm dừng'}</button>
              <button class="btn btn-danger btn-sm btn-del-account" data-acc-id="${a.id}">Xóa tài khoản</button>
            </div>
          </div>`;
        }).join('')
      : '<div class="meta-line">Chưa có tài khoản nào được lưu.</div>';

    const discBox = document.getElementById('discovered-models-box');
    const discovered = state.discoveredModels || [];
    if (discBox) {
      discBox.innerHTML = discovered.length
        ? discovered.slice(0, 30).map((d) => `
            <div class="list-item">
              <div class="row-between">
                <strong>${escapeHtml(d.displayName)} <code>${escapeHtml(d.modelId)}</code></strong>
                <span class="badge ${statusBadgeClass(d.effectiveStatus)}">${d.effectiveStatus}</span>
              </div>
              <div class="meta-line">Methods: ${(d.supportedMethods || []).join(', ') || '—'} • In/Out: ${d.inputTokenLimit}/${d.outputTokenLimit} • Adapter: ${d.isAdapterSupported ? 'Có' : 'Chưa triển khai'}</div>
            </div>
          `).join('')
        : '<div class="meta-line">Chưa chạy Google Model Discovery (chỉ truy vấn GET /v1beta/models, tốn 0 token).</div>';
    }

    const b = state.budget;
    document.getElementById('budget-mode').value = b.mode;
    const rtSel = document.getElementById('budget-routing-mode');
    if (rtSel) rtSel.value = b.routingMode || 'FreeMode';
    document.getElementById('budget-limit').value = b.approvedLimitUsd;
    document.getElementById('budget-allow-unknown').checked = b.allowUnknownCost;
    if (state.costEstimate) renderCostEstimateOptions(state.costEstimate);

    const cx = state.codex;
    if (cx) {
      const badge = document.getElementById('codex-conn-badge');
      if (badge) {
        badge.textContent = cx.connected ? 'CONNECTED' : (cx.mcpExecutableFound ? 'NOT_RUN_LIVE' : 'UNAVAILABLE');
        badge.className = `badge ${cx.connected ? 'badge-ok' : (cx.mcpExecutableFound ? 'badge-warn' : 'badge-err')}`;
      }
      const metaEl = document.getElementById('codex-status-meta');
      if (metaEl) {
        metaEl.innerHTML =
          `Codex CLI: <strong>${cx.codexInstalled ? 'Đã cài' : 'Chưa cài'}</strong> (${escapeHtml(cx.loginStatusText || '')})<br/>` +
          `Config TOML (${escapeHtml(cx.configPath || '')}): <strong>${cx.mcpServerConfigured ? 'Đã cấu hình [mcp_servers.ultimate_studio]' : (cx.configExists ? 'Chưa có ultimate_studio' : 'Chưa có file')}</strong><br/>` +
          `MCP Server: <code>${escapeHtml(cx.mcpExecutablePath || '')}</code>${cx.mcpWorkingSetMb != null ? ` • RAM: ${cx.mcpWorkingSetMb} MB` : ''}` +
          (cx.handshakeDetail ? `<br/>Handshake: <strong>${escapeHtml(cx.handshakeDetail)}</strong>` : '');
      }
      const tomlEl = document.getElementById('codex-toml-preview');
      if (tomlEl) tomlEl.value = cx.tomlSnippet || '';
      const toolsBox = document.getElementById('codex-tools-box');
      if (toolsBox && cx.discoveredTools && cx.discoveredTools.length) {
        toolsBox.textContent = `MCP Tools đã xác minh (${cx.discoveredTools.length}): ${cx.discoveredTools.join(', ')}`;
      }
    }

    const ledgerEl = document.getElementById('ledger-list');
    ledgerEl.innerHTML = state.ledger.length
      ? state.ledger.slice(0, MAX_LIST_ITEMS).map((l) => `
          <div class="list-item">
            <div class="row-between">
              <strong>${l.entryType}</strong>
              <span>${l.unit === 'USD' ? '$' : ''}${Number(l.amount).toFixed(2)} ${l.unit}</span>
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
      `Ngân sách: $${Number(state.budget.availableUsd).toFixed(2)} (${state.budget.mode} • ${state.budget.routingMode || 'FreeMode'})`;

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
    const availModels = state.models.filter((m) => m.runtimeStatus === 'Available').length;
    document.getElementById('overview-cards').innerHTML = `
      <div class="stat-card"><div class="meta-line">Models P0 trong Catalog</div><div class="stat-val">${state.models.length}</div></div>
      <div class="stat-card"><div class="meta-line">Model đang Available</div><div class="stat-val">${availModels}</div></div>
      <div class="stat-card"><div class="meta-line">Tài khoản đã lưu</div><div class="stat-val">${state.accounts.length}</div></div>
      <div class="stat-card"><div class="meta-line">Clip tạo qua API</div><div class="stat-val">${apiCompleted}</div></div>
    `;

    document.getElementById('settings-info').innerHTML = `
      <div><strong>Phiên bản:</strong> ${state.appVersion}</div>
      <div class="meta-line"><strong>Catalog Version:</strong> ${state.catalogVersion}</div>
      <div class="meta-line"><strong>Thư mục dữ liệu:</strong> ${escapeHtml(state.dataRoot)}</div>
    `;
    document.getElementById('logs-box').textContent = (state.logs || []).join('\n') || '(Chưa có log)';
  }

  function updateGlobalChromes() {
    const activeProj = state.projects.find((p) => p.id === state.activeProjectId);
    document.getElementById('active-project-pill').textContent = `Dự án: ${activeProj ? activeProj.name : '—'}`;
    document.getElementById('budget-summary-badge').textContent =
      `Ngân sách: $${Number(state.budget.availableUsd).toFixed(2)} (${state.budget.mode} • ${state.budget.routingMode || 'FreeMode'})`;

    const topSel = document.getElementById('topbar-project-select');
    topSel.innerHTML = state.projects.map((p) => `<option value="${p.id}">${escapeHtml(p.name)}</option>`).join('');
    topSel.value = state.activeProjectId;
  }

  function populateTemplateFormFromSelection() {
    const tpls = state?.templates || [];
    const selId = document.getElementById('uc-template-select')?.value;
    const t = tpls.find((x) => x.id === selId) || tpls[0];
    if (!t) return;
    document.getElementById('uc-template-desc').textContent =
      `${t.description} | Cấu trúc: ${t.scriptStructure} | Routing: ${t.routingMode} (${t.budgetMode}, $${Number(t.approvedBudgetUsd || 0).toFixed(2)})`;
    document.getElementById('uc-tpl-name').value = t.name;
    document.getElementById('uc-tpl-style').value = t.contentStyle;
    document.getElementById('uc-tpl-structure').value = t.scriptStructure;
    document.getElementById('uc-tpl-visual').value = t.visualStyle;
    document.getElementById('uc-tpl-voice').value = t.voiceSettings;
    document.getElementById('uc-tpl-subtitle').value = t.subtitleStyle;
    document.getElementById('uc-duration').value = t.targetDurationSec;
    document.getElementById('uc-ratio').value = t.aspectRatio;
    document.getElementById('uc-scenes-count').value = t.defaultSceneCount;
    document.getElementById('uc-prod-method').value = t.productionMethod;

    const charsBox = document.getElementById('uc-characters-box');
    const chars = (t.characters && t.characters.length) ? t.characters : (state.characters || []);
    charsBox.innerHTML = chars.length
      ? chars.map((c) => `
          <label class="checkbox-row list-item">
            <input type="checkbox" class="uc-char-check" value="${escapeHtml(c.name)}" checked />
            <span><strong>${escapeHtml(c.name)}</strong> (${escapeHtml(c.voiceName || 'Fenrir')}) — ${escapeHtml(c.role || '')}</span>
          </label>
        `).join('')
      : '<div class="meta-line">Mẫu này không dùng nhân vật cố định.</div>';
  }

  function workflowStatusClass(status) {
    if (status === 'Completed') return 'badge-ok';
    if (status === 'Failed' || status === 'Blocked' || status === 'Cancelled') return 'badge-err';
    return 'badge-warn';
  }

  function renderCreatorView() {
    const tpls = state.templates || [];
    const sel = document.getElementById('uc-template-select');
    const prev = sel.value;
    sel.innerHTML = tpls.map((t) => `<option value="${t.id}">${escapeHtml(t.name)} (${t.aspectRatio}, ${t.targetDurationSec}s)</option>`).join('');
    if (prev && tpls.some((t) => t.id === prev)) sel.value = prev;
    if (!sel.dataset.syncedOnce && tpls.length) {
      sel.dataset.syncedOnce = '1';
      populateTemplateFormFromSelection();
    }

    const readyAccs = (state.accounts || []).filter((a) => a.status === 'Ready');
    const geminiReady = readyAccs.some((a) => a.providerId === 'google_ai_studio_text') && readyAccs.some((a) => a.providerId === 'google_ai_studio_tts');
    const ffOk = state.ffmpeg?.available;
    const costNote = state.costEstimate?.options?.[0]?.unitBreakdown || 'Free Quota + Local';
    document.getElementById('uc-ai-status-summary').innerHTML =
      `<strong>Gemini API:</strong> ${geminiReady ? '<span style="color:#34d399">Sẵn sàng (Script + TTS)</span>' : 'Chưa cấu hình Key'} | ` +
      `<strong>FFmpeg Local:</strong> ${ffOk ? 'Sẵn sàng' : 'Chưa có'} | <strong>Ngân sách:</strong> $${Number(state.budget?.availableUsd || 0).toFixed(2)} (${state.budget?.mode})<br/>` +
      `<strong>Quy trình Gemini-First:</strong> ${escapeHtml(costNote)}. Nếu chưa có Video API trả phí ở $0, có thể Import MP4 hoặc dùng Google Flow Handoff.`;

    const run = state.activeWorkflowRun;
    const resumeBtn = document.getElementById('btn-creator-resume');
    const cancelBtn = document.getElementById('btn-creator-cancel');
    const exportBtn = document.getElementById('btn-uc-export-final');
    const stagesEl = document.getElementById('uc-workflow-stages');
    const finalPlayer = document.getElementById('creator-final-player');
    const finalEmpty = document.getElementById('creator-final-empty');

    if (!run) {
      document.getElementById('uc-run-meta').textContent = 'Chưa có tiến trình Creator cho dự án này. Hãy bấm Bắt đầu sản xuất.';
      stagesEl.innerHTML = '<div class="meta-line">8 công đoạn: Input → Script → Characters → Storyboard → Voice → Video → AutoEditor → Export.</div>';
      resumeBtn.disabled = true;
      cancelBtn.disabled = true;
      exportBtn.disabled = true;
      unloadMediaElement(finalPlayer);
      finalPlayer.classList.add('hidden');
      finalEmpty.classList.remove('hidden');
      return;
    }

    document.getElementById('uc-run-meta').textContent =
      `Run: ${run.id} • Nguồn: ${run.scriptSource || 'Auto'} (v${run.planVersion || 1}) • Mode: ${run.mode} • Tỉ lệ: ${run.aspectRatio} • Thời lượng: ${run.targetDurationSec}s • Stage: ${run.currentStage}${run.isPaused ? ' (Tạm dừng)' : ''}`;
    const srcSel = document.getElementById('uc-script-source');
    if (srcSel && run.scriptSource) srcSel.value = run.scriptSource;
    resumeBtn.disabled = !run.isPaused;
    cancelBtn.disabled = run.stages.every((s) => s.status === 'Completed' || s.status === 'Cancelled');

    stagesEl.innerHTML = (run.stages || []).map((st) => {
      const importBtn = st.stage === 'Script'
        ? `<button class="btn btn-secondary btn-sm btn-wf-import-script" data-run-id="${run.id}">Nhập kịch bản ngoài</button>`
        : (st.stage === 'Storyboard' || st.stage === 'Voice' || st.stage === 'Video')
          ? `<button class="btn btn-secondary btn-sm btn-wf-import-media" data-run-id="${run.id}" data-stage="${st.stage}">Import file (${st.stage})</button>`
          : '';
      return `
        <div class="list-item">
          <div class="row-between">
            <strong>${st.stage}</strong>
            <span class="badge ${workflowStatusClass(st.status)}">${st.status}</span>
          </div>
          <div class="meta-line">${escapeHtml(st.message)}</div>
          ${st.blockerReason ? `<div class="meta-line">Nguyên nhân: ${escapeHtml(st.blockerReason)}</div>` : ''}
          ${st.suggestedAction ? `<div class="meta-line">Gợi ý: ${escapeHtml(st.suggestedAction)}</div>` : ''}
          <div class="row-gap mt-sm">
            ${(st.status === 'Failed' || st.status === 'Blocked' || st.status === 'WaitingInput') ? `<button class="btn btn-secondary btn-sm btn-wf-retry" data-run-id="${run.id}" data-stage="${st.stage}">Thử lại</button>` : ''}
            ${importBtn}
          </div>
        </div>
      `;
    }).join('');

    if (run.finalMp4AssetId) {
      const finalAsset = (state.assets || []).find((a) => a.id === run.finalMp4AssetId);
      if (finalAsset) {
        finalPlayer.src = `https://assets.ultimate.local/${finalAsset.relativePath}`;
        finalPlayer.classList.remove('hidden');
        finalEmpty.classList.add('hidden');
        exportBtn.disabled = false;
        exportBtn.dataset.assetId = finalAsset.id;
        return;
      }
    }

    unloadMediaElement(finalPlayer);
    finalPlayer.classList.add('hidden');
    finalEmpty.classList.remove('hidden');
    exportBtn.disabled = true;
  }

  function applyState(nextState) {
    state = nextState;
    window.__studioState = state;
    window.__studioRefresh = () => sendIpc('bootstrap.state').then(applyState);

    const vidProvs = getVideoProviders();
    const provSel = document.getElementById('provider-select');
    const prevProv = provSel.value;
    provSel.innerHTML = vidProvs.map((p) => `<option value="${p.id}">${escapeHtml(p.displayName)}</option>`).join('');
    if (vidProvs.some((p) => p.id === prevProv)) provSel.value = prevProv;

    updateGlobalChromes();
    ['creator', 'overview', 'projects', 'model-center', 'ai-director', 'image-studio', 'video-pro', 'voice-studio', 'auto-editor', 'accounts', 'settings']
      .forEach((v) => dirtyViews.add(v));
    renderViewIfNeeded(activeViewId, true);
  }

  // ---- EVENTS ----
  document.querySelectorAll('.nav-item:not(.disabled)').forEach((btn) => {
    btn.addEventListener('click', () => setActiveView(btn.dataset.view));
  });

  document.getElementById('topbar-project-select').addEventListener('change', async (e) => {
    applyState(await sendIpc('project.select', { projectId: e.target.value }));
  });

  // Model Center events
  document.getElementById('mc-filter-task').addEventListener('change', renderModelCenter);
  document.getElementById('rt-task').addEventListener('change', renderModelCenter);
  document.getElementById('btn-save-model').addEventListener('click', async () => {
    try {
      const priceVal = document.getElementById('mc-price').value;
      const next = await sendIpc('model.save', {
        providerId: document.getElementById('mc-provider').value,
        id: document.getElementById('mc-model-id').value,
        displayName: document.getElementById('mc-display-name').value,
        taskType: document.getElementById('mc-task-type').value,
        costSource: document.getElementById('mc-cost-source').value,
        pricingUnit: document.getElementById('mc-unit').value,
        estimatedUnitPrice: priceVal !== '' ? Number(priceVal) : null,
        quotaScope: document.getElementById('mc-quota-scope').value,
        isDefaultForTask: document.getElementById('mc-default').checked
      });
      applyState(next);
      showToast('Đã lưu cấu hình model mới.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-test-smart-router')?.addEventListener('click', async () => {
    try {
      const dec = await sendIpc('router.select_model', {
        projectId: state.activeProjectId,
        taskType: document.getElementById('rt-task').value,
        routingMode: document.getElementById('rt-mode-test').value
      });
      const box = document.getElementById('rt-decision-box');
      if (box) {
        box.innerHTML = `<strong>${dec.allowed ? 'CHỌN MODEL:' : 'BLOCKED:'}</strong> ${escapeHtml(dec.reason)}` +
          (dec.consideredNotes || []).slice(0, 4).map((n) => `<br/>• ${escapeHtml(n)}`).join('');
      }
      showToast(dec.reason);
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-save-routing').addEventListener('click', async () => {
    try {
      const pVal = document.getElementById('rt-primary').value;
      if (!pVal) return;
      const [pp, pm] = pVal.split('::');
      const fVal = document.getElementById('rt-fallback').value;
      const [fp, fm] = fVal ? fVal.split('::') : [null, null];
      const next = await sendIpc('routing.save', {
        taskType: document.getElementById('rt-task').value,
        primaryProviderId: pp,
        primaryModelId: pm,
        fallbackProviderId: fp,
        fallbackModelId: fm
      });
      applyState(next);
      showToast('Đã lưu Smart Fallback Routing.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('models-list').addEventListener('click', async (e) => {
    const testBtn = e.target.closest('.btn-mc-test');
    if (testBtn) {
      try {
        const res = await sendIpc('model.test', { providerId: testBtn.dataset.pid, modelId: testBtn.dataset.mid });
        applyState(res.state);
        showToast(`${res.result.statusLabel}: ${res.result.detail}`);
      } catch (err) { showToast(err.message); }
      return;
    }
    const togBtn = e.target.closest('.btn-mc-toggle');
    if (togBtn) {
      applyState(await sendIpc('model.toggle', { providerId: togBtn.dataset.pid, modelId: togBtn.dataset.mid, isEnabled: togBtn.dataset.en === 'true' }));
      return;
    }
    const defBtn = e.target.closest('.btn-mc-default');
    if (defBtn) {
      applyState(await sendIpc('model.set_default', { providerId: defBtn.dataset.pid, modelId: defBtn.dataset.mid }));
      showToast('Đã đặt model mặc định.');
      return;
    }
    const delBtn = e.target.closest('.btn-mc-delete');
    if (delBtn) {
      applyState(await sendIpc('model.delete', { providerId: delBtn.dataset.pid, modelId: delBtn.dataset.mid }));
      showToast('Đã xóa cấu hình model.');
    }
  });

  // AI Director events
  document.getElementById('dir-model').addEventListener('change', () => populateStageSelectors('ScriptPrompt', 'dir-model', 'dir-account'));
  document.getElementById('btn-generate-script').addEventListener('click', async () => {
    try {
      const [pid, mid] = document.getElementById('dir-model').value.split('::');
      const aid = document.getElementById('dir-account').value;
      document.getElementById('dir-status-msg').textContent = 'Đang gọi Gemini Flash-Lite...';
      const res = await sendIpc('script.generate', {
        providerId: pid, modelId: mid, accountId: aid,
        idea: document.getElementById('dir-idea').value,
        style: document.getElementById('dir-style').value,
        sceneCount: Number(document.getElementById('dir-scenes-count').value || 4)
      });
      applyState(res.state);
      document.getElementById('dir-status-msg').textContent = res.result.success
        ? `Đã tạo ${res.result.scenes.length} phân cảnh.`
        : `Lỗi: ${res.result.errorMessage}`;
    } catch (err) {
      document.getElementById('dir-status-msg').textContent = err.message;
    }
  });

  document.getElementById('btn-save-scenes').addEventListener('click', async () => {
    const cards = Array.from(document.querySelectorAll('.scene-card'));
    const updated = (state.scenes || []).map((s, idx) => ({
      ...s,
      visualPrompt: cards[idx] ? cards[idx].querySelector('.scene-vp').value : s.visualPrompt,
      dialogue: cards[idx] ? cards[idx].querySelector('.scene-dlg').value : s.dialogue
    }));
    applyState(await sendIpc('scenes.save', { scenes: updated }));
    showToast('Đã lưu chỉnh sửa các phân cảnh.');
  });

  document.getElementById('scenes-list').addEventListener('click', (e) => {
    const sImg = e.target.closest('.btn-send-to-img');
    if (sImg) {
      const s = state.scenes[Number(sImg.dataset.idx)];
      document.getElementById('img-prompt').value = s.visualPrompt;
      setActiveView('image-studio');
      return;
    }
    const sVid = e.target.closest('.btn-send-to-vid');
    if (sVid) {
      const s = state.scenes[Number(sVid.dataset.idx)];
      document.getElementById('prompt-input').value = s.visualPrompt;
      setActiveView('video-pro');
      return;
    }
    const sTts = e.target.closest('.btn-send-to-tts');
    if (sTts) {
      const s = state.scenes[Number(sTts.dataset.idx)];
      document.getElementById('tts-text').value = s.dialogue;
      setActiveView('voice-studio');
    }
  });

  // Character & Image Studio events
  document.getElementById('btn-save-character').addEventListener('click', async () => {
    try {
      const next = await sendIpc('character.save', {
        name: document.getElementById('chr-name').value,
        role: document.getElementById('chr-role').value,
        appearanceDescription: document.getElementById('chr-appearance').value,
        outfitDescription: document.getElementById('chr-outfit').value,
        voiceName: document.getElementById('chr-voice').value
      });
      applyState(next);
      showToast('Đã lưu Character Profile.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('characters-list').addEventListener('click', async (e) => {
    const useBtn = e.target.closest('.btn-use-char');
    if (useBtn) {
      const c = state.characters[Number(useBtn.dataset.idx)];
      const cur = document.getElementById('img-prompt').value.trim();
      const snippet = `${c.name}: ${c.appearanceDescription}, ${c.outfitDescription}`;
      document.getElementById('img-prompt').value = cur ? `${cur}\n${snippet}` : snippet;
      return;
    }
    const delBtn = e.target.closest('.btn-del-char');
    if (delBtn) {
      applyState(await sendIpc('character.delete', { characterId: delBtn.dataset.id }));
      showToast('Đã xóa Character Profile.');
    }
  });

  document.getElementById('img-model').addEventListener('change', renderImageStudio);
  document.getElementById('btn-generate-image').addEventListener('click', async () => {
    try {
      const [pid, mid] = document.getElementById('img-model').value.split('::');
      const aid = document.getElementById('img-account').value;
      const seedRaw = document.getElementById('img-seed').value;
      document.getElementById('img-status-msg').textContent = 'Đang tạo ảnh FLUX.1 Schnell...';
      const res = await sendIpc('image.generate', {
        providerId: pid, modelId: mid, accountId: aid,
        prompt: document.getElementById('img-prompt').value,
        steps: Number(document.getElementById('img-steps').value || 4),
        seed: seedRaw !== '' ? Number(seedRaw) : null
      });
      applyState(res.state);
      document.getElementById('img-status-msg').textContent = res.result.success
        ? `Đã tạo ảnh ${res.result.asset.id}`
        : `Lỗi: ${res.result.errorMessage}`;
    } catch (err) {
      document.getElementById('img-status-msg').textContent = err.message;
    }
  });

  document.getElementById('images-list').addEventListener('click', (e) => {
    const pBtn = e.target.closest('.btn-preview-img');
    if (pBtn) {
      const img = document.getElementById('img-preview');
      img.src = `https://assets.ultimate.local/${pBtn.dataset.rel}`;
      img.classList.remove('hidden');
      document.getElementById('img-empty').classList.add('hidden');
      return;
    }
    const uBtn = e.target.closest('.btn-use-i2v');
    if (uBtn) {
      selectedImagePath = uBtn.dataset.path;
      document.getElementById('image-path-note').textContent = `Ảnh đầu: ${selectedImagePath}`;
      setActiveView('video-pro');
    }
  });

  // Voice Studio events
  document.getElementById('tts-model').addEventListener('change', renderVoiceStudio);
  document.getElementById('btn-generate-voice').addEventListener('click', async () => {
    try {
      const [pid, mid] = document.getElementById('tts-model').value.split('::');
      const aid = document.getElementById('tts-account').value;
      document.getElementById('tts-status-msg').textContent = 'Đang tạo giọng WAV...';
      const res = await sendIpc('voice.generate', {
        providerId: pid, modelId: mid, accountId: aid,
        text: document.getElementById('tts-text').value,
        voiceName: document.getElementById('tts-voice').value,
        styleInstruction: document.getElementById('tts-style').value
      });
      applyState(res.state);
      document.getElementById('tts-status-msg').textContent = res.result.success
        ? `Đã tạo WAV ${res.result.asset.id}`
        : `Lỗi: ${res.result.errorMessage}`;
    } catch (err) {
      document.getElementById('tts-status-msg').textContent = err.message;
    }
  });

  document.getElementById('audios-list').addEventListener('click', (e) => {
    const playBtn = e.target.closest('.btn-play-audio');
    if (!playBtn) return;
    const player = document.getElementById('audio-preview-player');
    player.src = `https://assets.ultimate.local/${playBtn.dataset.rel}`;
    player.classList.remove('hidden');
    player.play().catch(() => {});
  });

  // Auto Editor events
  document.getElementById('btn-check-ffmpeg').addEventListener('click', async () => {
    const res = await sendIpc('editor.check_ffmpeg');
    state.ffmpeg = res;
    renderAutoEditor();
    showToast(res.available ? 'FFmpeg & FFprobe sẵn sàng.' : res.info);
  });

  document.getElementById('btn-pick-ffmpeg').addEventListener('click', async () => {
    const res = await sendIpc('editor.pick_ffmpeg_path');
    if (!res.cancelled) {
      applyState(res.state);
      showToast(`Đã cấu hình FFmpeg: ${res.path}`);
    }
  });

  document.getElementById('btn-render-mp4').addEventListener('click', async () => {
    try {
      const videoAssetIds = Array.from(document.querySelectorAll('.ed-vid-check:checked')).map((c) => c.value);
      const audioAssetIds = Array.from(document.querySelectorAll('.ed-aud-check:checked')).map((c) => c.value);
      const ratioVal = document.getElementById('editor-ratio-preset').value;
      const [tw, th] = ratioVal ? ratioVal.split('x').map(Number) : [null, null];
      const ts = document.getElementById('editor-trim-start').value;
      const td = document.getElementById('editor-trim-dur').value;

      document.getElementById('editor-status-msg').textContent = 'Đang dựng MP4 bằng FFmpeg...';
      const res = await sendIpc('editor.render_mp4', {
        videoAssetIds,
        audioAssetIds,
        bgmAudioAssetId: document.getElementById('editor-bgm-select').value || null,
        voiceVolume: Number(document.getElementById('editor-voice-vol').value || 1.0),
        bgmVolume: Number(document.getElementById('editor-bgm-vol').value || 0.25),
        targetWidth: tw,
        targetHeight: th,
        trimStartSec: ts !== '' ? Number(ts) : null,
        trimDurationSec: td !== '' ? Number(td) : null,
        subtitleSrtContent: document.getElementById('editor-srt').value
      });
      applyState(res.state);
      if (res.result.success) {
        document.getElementById('editor-status-msg').textContent = `Xuất thành công: ${res.result.outputAsset.id}`;
        const p = res.result.probe;
        if (p && p.success) {
          document.getElementById('editor-probe-line').textContent =
            `FFprobe: ${p.width}×${p.height} • ${p.durationSeconds}s • Video: ${p.videoCodec} • Audio: ${p.audioCodec || 'none'} • ${(p.sizeBytes / 1024).toFixed(1)} KB`;
        }
      } else {
        document.getElementById('editor-status-msg').textContent = `Lỗi: ${res.result.errorMessage}`;
      }
    } catch (err) {
      document.getElementById('editor-status-msg').textContent = err.message;
    }
  });

  document.getElementById('edited-assets-list').addEventListener('click', async (e) => {
    const probeBtn = e.target.closest('.btn-probe-edited');
    if (probeBtn) {
      const p = await sendIpc('editor.probe_media', { assetId: probeBtn.dataset.assetId });
      document.getElementById('editor-probe-line').textContent = p.success
        ? `FFprobe: ${p.width}×${p.height} • ${p.durationSeconds}s • Video: ${p.videoCodec} • Audio: ${p.audioCodec || 'none'}`
        : `FFprobe lỗi: ${p.errorMessage}`;
      return;
    }
    const btn = e.target.closest('.btn-export-edited');
    if (!btn) return;
    const res = await sendIpc('asset.export', { assetId: btn.dataset.assetId });
    if (!res.cancelled) showToast(`Đã xuất MP4 tới: ${res.exportedPath}`);
  });

  // Video PRO events
  document.getElementById('provider-select').addEventListener('change', refreshModelAndAccountSelectors);
  document.getElementById('model-select').addEventListener('change', refreshModelParams);
  document.getElementById('account-select').addEventListener('change', updateEstimateAndGuard);
  document.getElementById('duration-select').addEventListener('change', updateEstimateAndGuard);
  document.getElementById('resolution-select').addEventListener('change', updateEstimateAndGuard);

  document.getElementById('btn-pick-image').addEventListener('click', async () => {
    const res = await sendIpc('image.pick_reference');
    if (!res.cancelled) {
      selectedImagePath = res.path;
      document.getElementById('image-path-note').textContent = `Ảnh đầu: ${res.path}`;
    }
  });

  document.getElementById('btn-pick-last-frame').addEventListener('click', async () => {
    const res = await sendIpc('image.pick_reference');
    if (!res.cancelled) {
      selectedLastFramePath = res.path;
      const note = document.getElementById('last-frame-note');
      note.textContent = `Last Frame: ${res.path}`;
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
        lastFrameImagePath: selectedLastFramePath,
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

  function renderHandoffBundle(bundle) {
    currentHandoffBundle = bundle;
    const guide = document.getElementById('handoff-checklist');
    guide.innerHTML = `<strong>Assisted Production — Google Flow (${escapeHtml(bundle.projectName)}):</strong><br/>` +
      `<strong>Character Bible:</strong><br/><pre style="white-space:pre-wrap;margin:4px 0;">${escapeHtml(bundle.characterBible)}</pre>` +
      bundle.checklist.map(escapeHtml).join('<br/>');
    guide.classList.remove('hidden');

    const box = document.getElementById('handoff-bundle-scenes');
    if (!box) return;
    box.innerHTML = (bundle.scenes || []).length
      ? bundle.scenes.map((s) => `
          <div class="list-item">
            <div class="row-between">
              <strong>Cảnh ${s.sceneIndex}: ${escapeHtml(s.title)}</strong>
              <span class="badge ${s.videoStatus === 'IMPORTED_READY' ? 'badge-ok' : 'badge-warn'}">${s.videoStatus} • ${s.aspectRatio} • ${s.durationSec}s</span>
            </div>
            <div class="meta-line">${escapeHtml(s.cameraMovement)} • ${escapeHtml(s.actionDescription)}</div>
            ${s.validationWarning ? `<div class="alert-warn mt-sm">${escapeHtml(s.validationWarning)}</div>` : ''}
            <div class="row-gap mt-sm">
              <button class="btn btn-secondary btn-sm btn-copy-scene-prompt" data-idx="${s.sceneIndex}">Copy Prompt cảnh</button>
              <button class="btn btn-accent btn-sm btn-import-scene-mp4" data-scene-id="${s.sceneId}">Import MP4 cho cảnh</button>
            </div>
          </div>
        `).join('')
      : '<div class="meta-line">Chưa có cảnh trong dự án. Hãy tạo phân cảnh ở AI Director trước.</div>';
  }

  document.getElementById('btn-build-handoff-bundle')?.addEventListener('click', async () => {
    try {
      const bundle = await sendIpc('handoff.build_production_package', {
        projectId: state.activeProjectId,
        providerId: 'google_flow_handoff'
      });
      renderHandoffBundle(bundle);
      showToast(`Đã chuẩn bị gói Handoff gồm ${(bundle.scenes || []).length} cảnh.`);
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-copy-full-bundle')?.addEventListener('click', async () => {
    try {
      const bundle = currentHandoffBundle || await sendIpc('handoff.build_production_package', {
        projectId: state.activeProjectId,
        providerId: 'google_flow_handoff'
      });
      renderHandoffBundle(bundle);
      if (navigator.clipboard && bundle.fullMarkdownPackage) {
        await navigator.clipboard.writeText(bundle.fullMarkdownPackage);
      }
      showToast('Đã copy toàn bộ Production Package (Character Bible + Scene Prompts).');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('handoff-bundle-scenes')?.addEventListener('click', async (e) => {
    const copyBtn = e.target.closest('.btn-copy-scene-prompt');
    if (copyBtn && currentHandoffBundle) {
      const sc = (currentHandoffBundle.scenes || []).find((x) => String(x.sceneIndex) === copyBtn.dataset.idx);
      if (sc && navigator.clipboard) {
        await navigator.clipboard.writeText(sc.formattedPrompt);
        showToast(`Đã copy prompt Cảnh ${sc.sceneIndex}.`);
      }
      return;
    }
    const impBtn = e.target.closest('.btn-import-scene-mp4');
    if (impBtn) {
      try {
        const res = await sendIpc('handoff.assign_scene_video', {
          sceneId: impBtn.dataset.sceneId,
          originType: 'ImportedHandoff',
          providerId: 'google_flow_handoff'
        });
        if (!res.cancelled) {
          selectedJobId = res.job.id;
          applyState(res.state);
          if (res.bundle) renderHandoffBundle(res.bundle);
          showToast(res.warning ? `Đã gán MP4 (Cảnh báo: ${res.warning})` : 'Đã Import & gắn MP4 cho cảnh thành công.');
        }
      } catch (err) { showToast(err.message); }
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
      showToast('Đã mở Google Flow (dự phòng thủ công).');
    } catch (err) { showToast(err.message); }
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
        showToast('Đã nhập file MP4 thật (IMPORTED).');
      }
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-export-mp4').addEventListener('click', async (e) => {
    const assetId = e.target.dataset.assetId;
    if (!assetId) return;
    const res = await sendIpc('asset.export', { assetId });
    if (!res.cancelled) showToast(`Đã xuất MP4 tới: ${res.exportedPath}`);
  });

  document.getElementById('jobs-list').addEventListener('click', async (e) => {
    const recBtn = e.target.closest('.btn-reconcile');
    if (recBtn) {
      e.stopPropagation();
      const res = await sendIpc('job.reconcile', { jobId: recBtn.dataset.jobId });
      applyState(res.state);
      showToast(`Đối soát xong: ${res.job.status}`);
      return;
    }
    const fbBtn = e.target.closest('.btn-fallback');
    if (fbBtn) {
      e.stopPropagation();
      const recs = await sendIpc('job.fallback_recommendations', {
        providerId: fbBtn.dataset.provider, errorCategory: fbBtn.dataset.err
      });
      const box = document.getElementById('fallback-box');
      box.innerHTML = `<strong>Phương án xử lý / dự phòng:</strong>` + recs.map((r) =>
        `<div class="meta-line">• <strong>${escapeHtml(r.title)}</strong>: ${escapeHtml(r.description)}</div>`).join('');
      box.classList.remove('hidden');
      return;
    }
    const item = e.target.closest('.job-item');
    if (item) { selectedJobId = item.dataset.jobId; renderJobs(); }
  });

  document.getElementById('btn-refresh-state').addEventListener('click', async () => {
    applyState(await sendIpc('bootstrap.state'));
  });

  // Accounts & Budget & Projects
  document.getElementById('acc-provider').addEventListener('change', updateAccountKeyGuide);
  document.getElementById('btn-save-account').addEventListener('click', async () => {
    try {
      const next = await sendIpc('account.save', {
        providerId: document.getElementById('acc-provider').value,
        label: document.getElementById('acc-label').value,
        authType: document.getElementById('acc-auth-type').value,
        secret: document.getElementById('acc-secret').value,
        scopeNote: document.getElementById('acc-scope').value,
        channelType: document.getElementById('acc-channel')?.value || null,
        externalProjectId: document.getElementById('acc-ext-project')?.value || null
      });
      document.getElementById('acc-secret').value = '';
      applyState(next);
      showToast('Đã lưu tài khoản (DPAPI).');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-open-account-console')?.addEventListener('click', async () => {
    try {
      const ch = document.getElementById('acc-channel')?.value || 'GoogleAiStudioApi';
      await sendIpc('account.open_console', { channelType: ch });
      showToast('Đã mở trang quản lý chính thức.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-check-health').addEventListener('click', async () => {
    try {
      const res = await sendIpc('provider.health', { providerId: document.getElementById('acc-provider').value });
      document.getElementById('health-result').textContent = `${res.statusLabel}: ${res.detail}`;
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('accounts-list').addEventListener('click', async (e) => {
    const discBtn = e.target.closest('.btn-discover-account');
    if (discBtn) {
      try {
        showToast('Đang đồng bộ danh sách model (/v1beta/models)...');
        const res = await sendIpc('account.discover_google_models', { accountId: discBtn.dataset.accId });
        applyState(res.state);
        document.getElementById('health-result').textContent = res.discovery.message;
        showToast(res.discovery.message);
      } catch (err) { showToast(err.message); }
      return;
    }
    const toggleBtn = e.target.closest('.btn-toggle-account');
    if (toggleBtn) {
      try {
        applyState(await sendIpc('account.toggle_status', { accountId: toggleBtn.dataset.accId }));
        showToast('Đã cập nhật trạng thái tài khoản.');
      } catch (err) { showToast(err.message); }
      return;
    }
    const delBtn = e.target.closest('.btn-del-account');
    if (!delBtn) return;
    applyState(await sendIpc('account.delete', { accountId: delBtn.dataset.accId }));
    showToast('Đã xóa tài khoản.');
  });

  async function saveGeminiQuick(verifyAndSync) {
    try {
      const apiKey = document.getElementById('gemini-quick-key')?.value || '';
      if (!apiKey.trim()) {
        showToast('Vui lòng nhập Google AI Studio API Key.');
        return;
      }
      if (verifyAndSync) showToast('Đang lưu DPAPI và đồng bộ model Gemini...');
      const res = await sendIpc('account.save_gemini_suite', {
        label: document.getElementById('gemini-quick-label')?.value || 'Gemini API Chính',
        scopeNote: document.getElementById('gemini-quick-scope')?.value || 'Free Tier',
        apiKey,
        verifyAndSync
      });
      document.getElementById('gemini-quick-key').value = '';
      applyState(res.state);
      const syncMsg = res.discovery ? ` • ${res.discovery.message}` : '';
      showToast(`Đã kích hoạt Gemini-First (Script + TTS)${syncMsg}`);
    } catch (err) { showToast(err.message); }
  }

  document.getElementById('btn-gemini-quick-save')?.addEventListener('click', () => saveGeminiQuick(false));
  document.getElementById('btn-gemini-quick-verify')?.addEventListener('click', () => saveGeminiQuick(true));
  document.getElementById('btn-open-aistudio-key')?.addEventListener('click', () => sendIpc('account.open_console', { channelType: 'GoogleAiStudioApi' }));
  document.getElementById('btn-uc-go-accounts')?.addEventListener('click', () => setActiveView('accounts'));

  document.getElementById('btn-save-budget').addEventListener('click', async () => {
    try {
      const next = await sendIpc('budget.update', {
        projectId: state.activeProjectId,
        mode: document.getElementById('budget-mode').value,
        routingMode: document.getElementById('budget-routing-mode')?.value || 'FreeMode',
        approvedLimitUsd: Number(document.getElementById('budget-limit').value || 0),
        allowUnknownCost: document.getElementById('budget-allow-unknown').checked
      });
      applyState(next);
      showToast('Đã cập nhật Smart Credit Guard & Smart Router.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-estimate-project')?.addEventListener('click', async () => {
    try {
      const est = await sendIpc('credit.estimate_project', {
        projectId: state.activeProjectId,
        durationSec: Number(document.getElementById('est-duration')?.value || 60),
        sceneCount: Number(document.getElementById('est-scenes')?.value || 10),
        retryBufferCount: Number(document.getElementById('est-retries')?.value || 2),
        requireMotionVideo: true
      });
      renderCostEstimateOptions(est);
      showToast('Đã cập nhật ước tính chi phí 4 phương án.');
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

  document.getElementById('btn-create-comedy-demo').addEventListener('click', async () => {
    try {
      const next = await sendIpc('project.create_comedy_demo');
      applyState(next);
      setActiveView('ai-director');
      showToast('Đã tạo Project Demo: Hài Chó Quê (9:16, 6 cảnh, 2 nhân vật).');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('projects-list').addEventListener('click', async (e) => {
    const item = e.target.closest('.list-item');
    if (!item || !item.dataset.projId) return;
    applyState(await sendIpc('project.select', { projectId: item.dataset.projId }));
    setActiveView('video-pro');
  });

  // Creator & Templates events
  document.getElementById('uc-template-select')?.addEventListener('change', populateTemplateFormFromSelection);

  document.getElementById('btn-uc-create-proj-tpl')?.addEventListener('click', async () => {
    try {
      const next = await sendIpc('template.create_project', {
        templateId: document.getElementById('uc-template-select').value,
        projectName: document.getElementById('uc-project-name').value,
        targetDurationSec: Number(document.getElementById('uc-duration').value || 36),
        aspectRatio: document.getElementById('uc-ratio').value
      });
      applyState(next);
      showToast('Đã tạo dự án mới từ Template.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-uc-dup-tpl')?.addEventListener('click', async () => {
    try {
      const srcId = document.getElementById('uc-template-select').value;
      const baseName = document.getElementById('uc-tpl-name').value || 'Mẫu mới';
      const res = await sendIpc('template.duplicate', { sourceTemplateId: srcId, newName: `${baseName} (Bản sao)` });
      applyState(res.state);
      document.getElementById('uc-template-select').value = res.template.id;
      populateTemplateFormFromSelection();
      showToast(`Đã nhân bản template '${res.template.name}'.`);
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-uc-del-tpl')?.addEventListener('click', async () => {
    try {
      const next = await sendIpc('template.delete', { templateId: document.getElementById('uc-template-select').value });
      applyState(next);
      populateTemplateFormFromSelection();
      showToast('Đã xóa template bản sao.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-uc-save-tpl')?.addEventListener('click', async () => {
    try {
      const res = await sendIpc('template.save', {
        id: document.getElementById('uc-template-select').value,
        name: document.getElementById('uc-tpl-name').value,
        contentStyle: document.getElementById('uc-tpl-style').value,
        scriptStructure: document.getElementById('uc-tpl-structure').value,
        visualStyle: document.getElementById('uc-tpl-visual').value,
        voiceSettings: document.getElementById('uc-tpl-voice').value,
        subtitleStyle: document.getElementById('uc-tpl-subtitle').value,
        aspectRatio: document.getElementById('uc-ratio').value,
        targetDurationSec: Number(document.getElementById('uc-duration').value || 36),
        defaultSceneCount: Number(document.getElementById('uc-scenes-count').value || 6),
        productionMethod: document.getElementById('uc-prod-method').value
      });
      applyState(res.state);
      showToast(`Đã lưu template '${res.template.name}'.`);
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-creator-start')?.addEventListener('click', async () => {
    try {
      const selectedChars = Array.from(document.querySelectorAll('.uc-char-check:checked')).map((x) => x.value);
      showToast('Đang khởi chạy Production Workflow...');
      const res = await sendIpc('creator.start', {
        existingProjectId: document.getElementById('uc-project-name').value ? null : state.activeProjectId,
        projectName: document.getElementById('uc-project-name').value,
        templateId: document.getElementById('uc-template-select').value,
        executionMode: document.getElementById('uc-exec-mode').value,
        idea: document.getElementById('uc-idea').value,
        prewrittenScript: document.getElementById('uc-prewritten-script').value,
        aspectRatio: document.getElementById('uc-ratio').value,
        targetDurationSec: Number(document.getElementById('uc-duration').value || 36),
        targetSceneCount: Number(document.getElementById('uc-scenes-count').value || 6),
        voiceName: document.getElementById('uc-voice').value,
        selectedCharacterNames: selectedChars,
        productionMethod: document.getElementById('uc-prod-method').value,
        scriptSource: document.getElementById('uc-script-source')?.value || 'GeminiApi',
        referenceLink: document.getElementById('uc-ref-link').value,
        referenceAudioPath: document.getElementById('uc-ref-audio').value
      });
      applyState(res.state);
      showToast(`Workflow ${res.run.id}: ${res.run.currentStage}`);
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-creator-resume')?.addEventListener('click', async () => {
    try {
      const run = state.activeWorkflowRun;
      if (!run) return;
      const res = await sendIpc('creator.resume', { runId: run.id, approveWaitingStage: true });
      applyState(res.state);
      showToast(`Đã tiếp tục workflow (${res.run.currentStage}).`);
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-creator-cancel')?.addEventListener('click', async () => {
    try {
      const run = state.activeWorkflowRun;
      if (!run) return;
      const res = await sendIpc('creator.cancel', { runId: run.id });
      applyState(res.state);
      showToast('Đã hủy workflow hiện tại.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('uc-workflow-stages')?.addEventListener('click', async (e) => {
    const retryBtn = e.target.closest('.btn-wf-retry');
    if (retryBtn) {
      try {
        const res = await sendIpc('creator.retry_stage', { runId: retryBtn.dataset.runId, stage: retryBtn.dataset.stage });
        applyState(res.state);
        showToast(`Đã thử lại ${retryBtn.dataset.stage}.`);
      } catch (err) { showToast(err.message); }
      return;
    }
    const impScriptBtn = e.target.closest('.btn-wf-import-script');
    if (impScriptBtn) {
      try {
        const text = document.getElementById('uc-prewritten-script').value;
        const res = await sendIpc('creator.import_script', { runId: impScriptBtn.dataset.runId, scriptText: text });
        applyState(res.state);
        showToast('Đã nạp kịch bản thay thế vào workflow.');
      } catch (err) { showToast(err.message); }
      return;
    }
    const impMediaBtn = e.target.closest('.btn-wf-import-media');
    if (impMediaBtn) {
      try {
        const res = await sendIpc('creator.pick_import_media', { runId: impMediaBtn.dataset.runId, targetStage: impMediaBtn.dataset.stage });
        if (!res.cancelled) {
          applyState(res.state);
          showToast(`Đã import tài nguyên cho ${impMediaBtn.dataset.stage}.`);
        }
      } catch (err) { showToast(err.message); }
    }
  });

  document.getElementById('btn-uc-export-final')?.addEventListener('click', async (e) => {
    const assetId = e.target.dataset.assetId;
    if (!assetId) return;
    const res = await sendIpc('asset.export', { assetId });
    if (!res.cancelled) showToast(`Đã xuất MP4 tới: ${res.exportedPath}`);
  });

  document.getElementById('btn-uc-switch-source')?.addEventListener('click', async () => {
    try {
      const run = state.activeWorkflowRun;
      const src = document.getElementById('uc-script-source')?.value || 'Auto';
      if (!run) {
        showToast(`Đã chọn nguồn kịch bản ${src} cho lượt chạy mới.`);
        return;
      }
      const res = await sendIpc('creator.set_script_source', { runId: run.id, scriptSource: src });
      applyState(res.state);
      showToast(`Đã chuyển nguồn sang ${src} mà không mất dữ liệu cũ.`);
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-open-aistudio-home')?.addEventListener('click', () => sendIpc('account.open_console', { channelType: 'google_ai_studio' }));
  document.getElementById('btn-open-cf-dash')?.addEventListener('click', () => sendIpc('account.open_console', { channelType: 'cloudflare' }));
  document.getElementById('btn-open-flow-home')?.addEventListener('click', () => sendIpc('account.open_console', { channelType: 'GoogleFlowSubscription' }));

  document.getElementById('btn-codex-refresh')?.addEventListener('click', async () => {
    try {
      state.codex = await sendIpc('codex.status');
      renderAccountsAndBudget();
      showToast(state.codex.codexInstalled ? 'Đã phát hiện Codex CLI.' : 'Chưa cài Codex CLI trên máy.');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-codex-test-mcp')?.addEventListener('click', async () => {
    try {
      showToast('Đang kiểm thử STDIO MCP handshake thật...');
      state.codex = await sendIpc('codex.test_mcp_handshake');
      renderAccountsAndBudget();
      showToast(state.codex.handshakeDetail || state.codex.connectionStatusLabel);
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-codex-save-config')?.addEventListener('click', async () => {
    try {
      state.codex = await sendIpc('codex.save_mcp_config');
      renderAccountsAndBudget();
      showToast('Đã cập nhật [mcp_servers.ultimate_studio] vào ~/.codex/config.toml (an toàn).');
    } catch (err) { showToast(err.message); }
  });

  document.getElementById('btn-codex-copy-toml')?.addEventListener('click', async () => {
    const text = document.getElementById('codex-toml-preview')?.value || state.codex?.tomlSnippet || '';
    if (text) {
      await navigator.clipboard.writeText(text);
      showToast('Đã copy cấu hình TOML cho Codex.');
    }
  });

  document.getElementById('btn-codex-copy-prompt')?.addEventListener('click', async () => {
    const prompt = state.codex?.samplePrompt || '';
    if (prompt) {
      await navigator.clipboard.writeText(prompt);
      showToast('Đã copy prompt mẫu 45s (Cậu Vàng vay tiền Mực Lì).');
    }
  });

  document.getElementById('btn-codex-open-terminal')?.addEventListener('click', async () => {
    await sendIpc('codex.open_terminal');
    showToast('Đã mở terminal Codex.');
  });

  sendIpc('bootstrap.state').then(applyState).catch((err) => showToast(err.message));
})();
