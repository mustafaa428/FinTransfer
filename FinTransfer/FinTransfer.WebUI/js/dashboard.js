/**
 * Ana Hesaplar, Hızlı İşlemler ve Hesap Hareketleri Sayfası Kontrolcüsü (index.html)
 */
import { CONFIG } from "./config.js";
import {
  apiRequest,
  registerUnauthorizedHandler,
  registerSessionActivityHandler
} from "./api.js";
import {
  showToast,
  showConfirmModal,
  formatMoney,
  formatDateTime,
  shortUuid,
  escapeHtml
} from "./ui.js";
import {
  logout,
  getSavedSession,
  saveSession,
  clearSessionStorage,
  startSessionTimer,
  stopSessionTimer,
  resetSessionTimer
} from "./auth.js";

const state = {
  user: null,
  accounts: [],
  selectedAccountId: null,
  ledger: {
    items: [],
    pageNumber: 1,
    pageSize: CONFIG.DEFAULT_PAGE_SIZE,
    totalCount: 0,
    totalPages: 1,
    type: "",
    direction: "",
    startDateUtc: "",
    endDateUtc: ""
  }
};

const $ = (id) => document.getElementById(id);

function getSelectedAccount() {
  return state.accounts.find((a) => (a.accountId || a.id) === state.selectedAccountId) || null;
}

function isManagerRole() {
  return String(state.user?.role || "").toLowerCase() === "admin";
}

function redirectToLogin() {
  stopSessionTimer();
  clearSessionStorage();
  window.location.href = "./login.html";
}

function renderHeaderUser() {
  if (!state.user) return;
  const fullName = state.user.fullName || "Müşteri";
  const initials = fullName
    .split(" ")
    .map((p) => p[0])
    .join("")
    .slice(0, 2)
    .toUpperCase();

  $("header-user-avatar").textContent = initials || "FT";
  $("header-user-name").textContent = fullName;

  const roleBadge = $("header-user-role");
  roleBadge.textContent = isManagerRole() ? "Yetkili" : "Müşteri";
  roleBadge.className = `badge ${isManagerRole() ? "badge-warning" : "badge-info"}`;

  if (isManagerRole() && $("nav-reports-link")) {
    $("nav-reports-link").classList.remove("hidden");
  }
}

async function refreshAllData() {
  if (!state.user) return;

  if (!state.user.customerId && isManagerRole()) {
    try {
      const listRes = await apiRequest(
        `/api/Customers?search=${encodeURIComponent(state.user.email)}&pageNumber=1&pageSize=5`,
        { silentError: true }
      );
      const items = Array.isArray(listRes) ? listRes : listRes?.items || [];
      const found = items.find((c) => c.email?.toLowerCase() === state.user.email.toLowerCase());
      if (found) {
        state.user.customerId = found.customerId || found.id;
        state.user.fullName = found.fullName || state.user.fullName;
        saveSession(state.user);
        renderHeaderUser();
      }
    } catch {
      // Devam et
    }
  }

  if (state.user.customerId) {
    try {
      const profile = await apiRequest(`/api/Customers/${state.user.customerId}`, { silentError: true });
      if (profile && typeof profile === "object") {
        state.user.fullName = profile.fullName || state.user.fullName;
        state.user.email = profile.email || state.user.email;
        if (profile.role) state.user.role = profile.role;
        saveSession(state.user);
        renderHeaderUser();
      }
    } catch {
      // Mevcut bilgiyi koru
    }
    await loadCustomerAccounts();
  } else {
    renderAccountsList();
  }
}

async function loadCustomerAccounts() {
  if (!state.user?.customerId) return;
  try {
    const accounts = await apiRequest(`/api/Accounts/customer/${state.user.customerId}`);
    state.accounts = Array.isArray(accounts) ? accounts : accounts?.items || [];

    if (state.accounts.length > 0) {
      const stillExists = state.accounts.some((a) => (a.accountId || a.id) === state.selectedAccountId);
      if (!stillExists) {
        state.selectedAccountId = state.accounts[0].accountId || state.accounts[0].id;
      }
    } else {
      state.selectedAccountId = null;
    }

    renderAccountsList();
    updateTransactionSourceDisplays();

    if (state.selectedAccountId) {
      await Promise.all([loadSelectedAccountSummary(), loadAccountLedger()]);
    } else {
      renderEmptySummary();
      renderEmptyLedger();
    }
  } catch {
    renderAccountsList();
  }
}

function renderAccountsList() {
  const container = $("accounts-list");
  if (!container) return;

  if (!state.accounts || state.accounts.length === 0) {
    container.innerHTML = `
      <div class="empty-state">
        Henüz tanımlı bir vadesiz hesabınız bulunmuyor.<br/>
        <strong>"Yeni Hesap Aç"</strong> butonunu kullanarak TRY, USD veya EUR hesabı oluşturabilirsiniz.
      </div>
    `;
    return;
  }

  container.innerHTML = "";
  state.accounts.forEach((acc) => {
    const accId = acc.accountId || acc.id;
    const isSelected = accId === state.selectedAccountId;
    const isActive = String(acc.status).toLowerCase() === "active";

    const card = document.createElement("div");
    card.className = `account-card ${isSelected ? "selected" : ""}`;
    card.dataset.currency = acc.currency || "TRY";

    card.innerHTML = `
      <div class="account-card-top">
        <span class="account-name">${escapeHtml(acc.accountName || "Vadesiz Hesap")}</span>
        <div style="display:flex; gap:6px; align-items:center;">
          <span class="badge badge-neutral">${escapeHtml(acc.currency || "TRY")}</span>
          <span class="badge ${isActive ? "badge-success" : "badge-danger"}">
            ${isActive ? "Active" : "Passive"}
          </span>
        </div>
      </div>
      <div class="account-balance tabular-nums">
        ${formatMoney(acc.balance, acc.currency)}
      </div>
      <div class="account-id-row">
        <span>Hesap Numarası</span>
        <button type="button" class="copy-chip" data-copy-id="${escapeHtml(accId)}" title="Tam hesap numarasını kopyala">
          <span>${shortUuid(accId)}</span>
          <span>Kopyala</span>
        </button>
      </div>
    `;

    card.addEventListener("click", async (e) => {
      const copyBtn = e.target.closest("[data-copy-id]");
      if (copyBtn) {
        e.stopPropagation();
        await copyTextToClipboard(copyBtn.dataset.copyId);
        return;
      }

      if (state.selectedAccountId !== accId) {
        state.selectedAccountId = accId;
        state.ledger.pageNumber = 1;
        renderAccountsList();
        updateTransactionSourceDisplays();
        await Promise.all([loadSelectedAccountSummary(), loadAccountLedger()]);
      }
    });

    container.appendChild(card);
  });
}

async function copyTextToClipboard(text) {
  try {
    await navigator.clipboard.writeText(text);
    showToast({
      type: "info",
      title: "Kopyalandı",
      message: `${text} panoya kopyalandı.`,
      duration: 2600
    });
  } catch {
    showToast({
      type: "warning",
      title: "Hesap Numarası",
      message: text,
      duration: 4000
    });
  }
}

async function loadSelectedAccountSummary() {
  const acc = getSelectedAccount();
  if (!acc) return;
  const accId = acc.accountId || acc.id;

  try {
    const summary = await apiRequest(`/api/Reports/accounts/${accId}/summary`, { silentError: true });
    const currency = summary?.currency || acc.currency || "TRY";

    $("summary-total-inflow").textContent = formatMoney(
      summary?.totalCredits ?? summary?.totalDeposits ?? summary?.totalInflow ?? 0,
      currency
    );
    $("summary-total-outflow").textContent = formatMoney(
      summary?.totalDebits ?? summary?.totalWithdrawals ?? summary?.totalOutflow ?? 0,
      currency
    );
    $("summary-net-flow").textContent = formatMoney(
      summary?.netFlow ?? summary?.netChange ?? ((summary?.totalCredits ?? 0) - (summary?.totalDebits ?? 0)),
      currency
    );
    $("summary-tx-count").textContent = String(
      summary?.transactionCount ?? summary?.totalTransactions ?? summary?.entryCount ?? 0
    );
  } catch {
    renderEmptySummary();
  }
}

function renderEmptySummary() {
  $("summary-total-inflow").textContent = "-";
  $("summary-total-outflow").textContent = "-";
  $("summary-net-flow").textContent = "-";
  $("summary-tx-count").textContent = "0";
}

function updateTransactionSourceDisplays() {
  const acc = getSelectedAccount();
  const labelText = acc
    ? `${acc.accountName} (${acc.currency}) — Bakiye: ${formatMoney(acc.balance, acc.currency)}`
    : "Lütfen sol panelden bir hesap seçin";

  $("tx-active-account-banner").textContent = labelText;

  const targetSelect = $("transfer-target-select");
  if (targetSelect) {
    const currentVal = $("transfer-target-id").value;
    targetSelect.innerHTML = `<option value="">-- Kendi hesaplarımdan seç veya aşağıya gir --</option>`;
    state.accounts.forEach((a) => {
      const id = a.accountId || a.id;
      if (id !== state.selectedAccountId) {
        const opt = document.createElement("option");
        opt.value = id;
        opt.textContent = `${a.accountName} (${a.currency}) - ${shortUuid(id)}`;
        targetSelect.appendChild(opt);
      }
    });
    if (currentVal) targetSelect.value = currentVal;
  }
}

function setupTransactionTabs() {
  const buttons = document.querySelectorAll("[data-tx-tab]");
  buttons.forEach((btn) => {
    btn.addEventListener("click", () => {
      const target = btn.dataset.txTab;
      buttons.forEach((b) => b.classList.toggle("active", b.dataset.txTab === target));
      $("form-deposit").classList.toggle("hidden", target !== "deposit");
      $("form-withdraw").classList.toggle("hidden", target !== "withdraw");
      $("form-transfer").classList.toggle("hidden", target !== "transfer");
    });
  });
}

async function handleDepositSubmit(e) {
  e.preventDefault();
  const acc = getSelectedAccount();
  if (!acc) {
    showToast({ type: "warning", title: "Hesap Seçilmedi", message: "Lütfen önce işlem yapılacak hesabı seçin." });
    return;
  }

  const amount = parseFloat($("deposit-amount").value);
  const description = $("deposit-description").value.trim() || "Hesaba para yatırma";

  if (!amount || amount <= 0) {
    showToast({ type: "warning", title: "Geçersiz Tutar", message: "Yatırılacak tutar 0'dan büyük olmalıdır." });
    return;
  }

  const accId = acc.accountId || acc.id;
  await apiRequest("/api/Transactions/deposit", {
    method: "POST",
    body: { accountId: accId, amount, description },
    successMessage: `${formatMoney(amount, acc.currency)} tutarında para yatırma tamamlandı.`
  });

  $("form-deposit").reset();
  await loadCustomerAccounts();
}

async function handleWithdrawSubmit(e) {
  e.preventDefault();
  const acc = getSelectedAccount();
  if (!acc) {
    showToast({ type: "warning", title: "Hesap Seçilmedi", message: "Lütfen önce işlem yapılacak hesabı seçin." });
    return;
  }

  const amount = parseFloat($("withdraw-amount").value);
  const description = $("withdraw-description").value.trim() || "Hesaptan para çekme";

  if (!amount || amount <= 0) {
    showToast({ type: "warning", title: "Geçersiz Tutar", message: "Çekilecek tutar 0'dan büyük olmalıdır." });
    return;
  }

  const accId = acc.accountId || acc.id;
  const confirmed = await showConfirmModal({
    title: "Para Çekme Onayı",
    message: "Seçili hesabınızdan nakit çıkış işlemi gerçekleştirilecektir. Devam etmek istiyor musunuz?",
    amount: formatMoney(amount, acc.currency),
    details: [
      { label: "Kaynak Hesap", value: `${acc.accountName} (${acc.currency})` },
      { label: "Hesap No", value: accId },
      { label: "Açıklama", value: description }
    ],
    confirmText: "Para Çekmeyi Onayla",
    type: "danger"
  });

  if (!confirmed) return;

  await apiRequest("/api/Transactions/withdraw", {
    method: "POST",
    body: { accountId: accId, amount, description },
    successMessage: `${formatMoney(amount, acc.currency)} tutarında para çekme işlemi onaylandı.`
  });

  $("form-withdraw").reset();
  await loadCustomerAccounts();
}

async function handleTransferSubmit(e) {
  e.preventDefault();
  const acc = getSelectedAccount();
  if (!acc) {
    showToast({ type: "warning", title: "Hesap Seçilmedi", message: "Lütfen önce gönderici hesabı seçin." });
    return;
  }

  const sourceAccountId = acc.accountId || acc.id;
  const targetAccountId = $("transfer-target-id").value.trim();
  const amount = parseFloat($("transfer-amount").value);
  const description = $("transfer-description").value.trim() || "Hesaplar arası para transferi";

  if (!targetAccountId) {
    showToast({ type: "warning", title: "Alıcı Eksik", message: "Lütfen hedef hesap numarasını girin." });
    return;
  }
  if (targetAccountId === sourceAccountId) {
    showToast({ type: "warning", title: "Geçersiz Hedef", message: "Kaynak ve hedef hesap aynı olamaz." });
    return;
  }
  if (!amount || amount <= 0) {
    showToast({ type: "warning", title: "Geçersiz Tutar", message: "Transfer tutarı 0'dan büyük olmalıdır." });
    return;
  }

  const confirmed = await showConfirmModal({
    title: "Para Transferi Onayı",
    message: "Belirtilen tutar alıcı hesaba aktarılacaktır. Onaylıyor musunuz?",
    amount: formatMoney(amount, acc.currency),
    details: [
      { label: "Gönderen Hesap", value: `${acc.accountName} (${shortUuid(sourceAccountId)})` },
      { label: "Alıcı Hesap", value: targetAccountId },
      { label: "Açıklama", value: description }
    ],
    confirmText: "Transferi Gerçekleştir",
    type: "primary"
  });

  if (!confirmed) return;

  await apiRequest("/api/Transactions/transfer", {
    method: "POST",
    body: { sourceAccountId, targetAccountId, amount, description },
    successMessage: `${formatMoney(amount, acc.currency)} transfer başarıyla gerçekleştirildi.`
  });

  $("form-transfer").reset();
  await loadCustomerAccounts();
}

async function loadAccountLedger() {
  const acc = getSelectedAccount();
  if (!acc) {
    renderEmptyLedger();
    return;
  }

  const accId = acc.accountId || acc.id;
  const params = new URLSearchParams();
  params.set("sortBy", "createdAt");
  params.set("sortDirection", "desc");
  params.set("pageNumber", String(state.ledger.pageNumber));
  params.set("pageSize", String(state.ledger.pageSize));

  if (state.ledger.type) params.set("type", state.ledger.type);
  if (state.ledger.direction) params.set("direction", state.ledger.direction);
  if (state.ledger.startDateUtc) params.set("startDateUtc", new Date(state.ledger.startDateUtc).toISOString());
  if (state.ledger.endDateUtc) params.set("endDateUtc", new Date(state.ledger.endDateUtc).toISOString());

  try {
    const data = await apiRequest(`/api/Accounts/${accId}/ledger?${params.toString()}`);

    if (Array.isArray(data)) {
      state.ledger.items = data;
      state.ledger.totalCount = data.length;
      state.ledger.totalPages = 1;
    } else {
      state.ledger.items = data?.items || data?.entries || [];
      state.ledger.totalCount = data?.totalCount ?? state.ledger.items.length;
      state.ledger.totalPages = Math.max(1, data?.totalPages ?? Math.ceil(state.ledger.totalCount / state.ledger.pageSize));
    }

    renderLedgerTable(acc.currency);
  } catch {
    renderEmptyLedger();
  }
}

function renderLedgerTable(currency = "TRY") {
  const tbody = $("ledger-tbody");
  const infoEl = $("ledger-pagination-info");
  const prevBtn = $("ledger-prev-btn");
  const nextBtn = $("ledger-next-btn");

  if (!state.ledger.items || state.ledger.items.length === 0) {
    renderEmptyLedger();
    return;
  }

  tbody.innerHTML = "";
  state.ledger.items.forEach((entry) => {
    const isCredit = String(entry.direction).toLowerCase() === "credit";
    const txType = entry.transactionType || entry.type || "-";
    const refNo = entry.referenceNumber || entry.transactionReference || "-";

    const tr = document.createElement("tr");
    tr.innerHTML = `
      <td class="tabular-nums text-xs">${formatDateTime(entry.createdAt || entry.timestamp)}</td>
      <td class="mono text-xs">${escapeHtml(refNo)}</td>
      <td><span class="badge badge-neutral">${escapeHtml(txType)}</span></td>
      <td>
        <span class="badge ${isCredit ? "badge-success" : "badge-danger"}">
          ${isCredit ? "Credit (+)" : "Debit (-)"}
        </span>
      </td>
      <td>${escapeHtml(entry.description || "-")}</td>
      <td class="text-right tabular-nums ${isCredit ? "amount-credit" : "amount-debit"}">
        ${isCredit ? "+" : "-"}${formatMoney(entry.amount, entry.currency || currency)}
      </td>
      <td class="text-right tabular-nums" style="font-weight:600;">
        ${formatMoney(entry.balanceAfter, entry.currency || currency)}
      </td>
    `;
    tbody.appendChild(tr);
  });

  infoEl.textContent = `Sayfa ${state.ledger.pageNumber} / ${state.ledger.totalPages} (Toplam ${state.ledger.totalCount} kayıt)`;
  prevBtn.disabled = state.ledger.pageNumber <= 1;
  nextBtn.disabled = state.ledger.pageNumber >= state.ledger.totalPages;
}

function renderEmptyLedger() {
  $("ledger-tbody").innerHTML = `
    <tr>
      <td colspan="7" class="empty-state">Seçili kriterlere uygun hesap hareketi bulunamadı.</td>
    </tr>
  `;
  $("ledger-pagination-info").textContent = "Sayfa 1 / 1";
  $("ledger-prev-btn").disabled = true;
  $("ledger-next-btn").disabled = true;
}

async function handleReferenceLookup(e) {
  e.preventDefault();
  const ref = $("ref-search-input").value.trim();
  const box = $("ref-search-result");
  if (!ref) {
    box.classList.add("hidden");
    return;
  }

  try {
    const tx = await apiRequest(`/api/Transactions/reference/${encodeURIComponent(ref)}`);
    box.classList.remove("hidden");
    box.innerHTML = `
      <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:8px;">
        <strong class="mono">${escapeHtml(tx.referenceNumber || ref)}</strong>
        <span class="badge badge-info">${escapeHtml(tx.type || tx.transactionType || "İşlem")}</span>
      </div>
      <div class="metrics-grid-2 text-xs">
        <div><span class="muted">Tutar:</span> <strong class="tabular-nums">${formatMoney(tx.amount, tx.currency || "TRY")}</strong></div>
        <div><span class="muted">Tarih:</span> <strong>${formatDateTime(tx.createdAt)}</strong></div>
        <div><span class="muted">İşlem No:</span> <span class="mono">${escapeHtml(tx.transactionId || tx.id || "-")}</span></div>
        <div><span class="muted">Açıklama:</span> <span>${escapeHtml(tx.description || "-")}</span></div>
      </div>
    `;
  } catch {
    box.classList.add("hidden");
  }
}

function openNewAccountModal() {
  if (!state.user?.customerId) {
    showToast({
      type: "warning",
      title: "Müşteri Kaydı Bulunamadı",
      message: "Hesap açabilmek için geçerli bir müşteri oturumu gereklidir."
    });
    return;
  }

  const backdrop = document.createElement("div");
  backdrop.className = "modal-backdrop";
  backdrop.innerHTML = `
    <div class="modal-card" role="dialog" aria-modal="true">
      <div class="modal-header">
        <h3 class="text-lg">Yeni Vadesiz Hesap Aç</h3>
        <button type="button" class="toast-close" id="close-new-acc-modal">×</button>
      </div>
      <form id="new-account-form" class="form-grid">
        <div class="form-group">
          <label class="form-label" for="new-acc-name">Hesap Adı</label>
          <input class="input" id="new-acc-name" type="text" placeholder="Örn: Birikim TRY Hesabı" required maxlength="80" />
        </div>
        <div class="form-group">
          <label class="form-label" for="new-acc-currency">Para Birimi</label>
          <select class="select" id="new-acc-currency" required>
            <option value="TRY">TRY — Türk Lirası</option>
            <option value="USD">USD — Amerikan Doları</option>
            <option value="EUR">EUR — Euro</option>
          </select>
        </div>
        <div class="modal-actions">
          <button type="button" class="btn btn-secondary" id="cancel-new-acc-modal">Vazgeç</button>
          <button type="submit" class="btn btn-primary">Hesabı Oluştur</button>
        </div>
      </form>
    </div>
  `;

  document.body.appendChild(backdrop);

  const closeModal = () => backdrop.remove();
  backdrop.querySelector("#close-new-acc-modal").addEventListener("click", closeModal);
  backdrop.querySelector("#cancel-new-acc-modal").addEventListener("click", closeModal);
  backdrop.addEventListener("click", (e) => {
    if (e.target === backdrop) closeModal();
  });

  backdrop.querySelector("#new-account-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const accountName = backdrop.querySelector("#new-acc-name").value.trim();
    const currency = backdrop.querySelector("#new-acc-currency").value;

    await apiRequest("/api/Accounts", {
      method: "POST",
      body: {
        customerId: state.user.customerId,
        accountName,
        currency
      },
      successMessage: `${accountName} (${currency}) hesabı oluşturuldu.`
    });

    closeModal();
    await loadCustomerAccounts();
  });
}

function openProfileModal() {
  if (!state.user?.customerId) {
    showToast({ type: "warning", title: "Profil Bilgisi Yok", message: "Güncellenecek müşteri kaydı bulunamadı." });
    return;
  }

  const backdrop = document.createElement("div");
  backdrop.className = "modal-backdrop";
  backdrop.innerHTML = `
    <div class="modal-card" role="dialog" aria-modal="true">
      <div class="modal-header">
        <h3 class="text-lg">Profil Bilgilerini Güncelle</h3>
        <button type="button" class="toast-close" id="close-profile-modal">×</button>
      </div>
      <form id="profile-update-form" class="form-grid">
        <div class="form-group">
          <label class="form-label">Müşteri Numarası</label>
          <input class="input mono text-xs" type="text" value="${escapeHtml(state.user.customerId)}" disabled />
        </div>
        <div class="form-group">
          <label class="form-label" for="prof-fullname">Ad Soyad</label>
          <input class="input" id="prof-fullname" type="text" value="${escapeHtml(state.user.fullName || "")}" required />
        </div>
        <div class="form-group">
          <label class="form-label" for="prof-email">E-posta Adresi</label>
          <input class="input" id="prof-email" type="email" value="${escapeHtml(state.user.email || "")}" required />
        </div>
        <div class="modal-actions">
          <button type="button" class="btn btn-secondary" id="cancel-profile-modal">Vazgeç</button>
          <button type="submit" class="btn btn-primary">Değişiklikleri Kaydet</button>
        </div>
      </form>
    </div>
  `;

  document.body.appendChild(backdrop);

  const closeModal = () => backdrop.remove();
  backdrop.querySelector("#close-profile-modal").addEventListener("click", closeModal);
  backdrop.querySelector("#cancel-profile-modal").addEventListener("click", closeModal);
  backdrop.addEventListener("click", (e) => {
    if (e.target === backdrop) closeModal();
  });

  backdrop.querySelector("#profile-update-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const fullName = backdrop.querySelector("#prof-fullname").value.trim();
    const email = backdrop.querySelector("#prof-email").value.trim();

    await apiRequest(`/api/Customers/${state.user.customerId}`, {
      method: "PUT",
      body: {
        customerId: state.user.customerId,
        fullName,
        email
      },
      successMessage: "Profil bilgileriniz güncellendi."
    });

    state.user.fullName = fullName;
    state.user.email = email;
    saveSession(state.user);
    renderHeaderUser();
    closeModal();
  });
}

document.addEventListener("DOMContentLoaded", async () => {
  const existingUser = getSavedSession();
  if (!existingUser) {
    redirectToLogin();
    return;
  }

  state.user = existingUser;
  registerUnauthorizedHandler(() => redirectToLogin());
  registerSessionActivityHandler(() => resetSessionTimer());

  renderHeaderUser();
  startSessionTimer(() => redirectToLogin());
  setupTransactionTabs();

  $("btn-open-new-account").addEventListener("click", openNewAccountModal);
  $("btn-open-profile").addEventListener("click", openProfileModal);
  $("btn-refresh-all").addEventListener("click", async () => {
    await refreshAllData();
    showToast({ type: "info", title: "Güncellendi", message: "Hesap ve hareket bilgileri yenilendi.", duration: 2200 });
  });
  $("btn-logout").addEventListener("click", async () => {
    await logout();
    redirectToLogin();
  });

  $("form-deposit").addEventListener("submit", handleDepositSubmit);
  $("form-withdraw").addEventListener("submit", handleWithdrawSubmit);
  $("form-transfer").addEventListener("submit", handleTransferSubmit);

  $("transfer-target-select").addEventListener("change", (e) => {
    if (e.target.value) {
      $("transfer-target-id").value = e.target.value;
    }
  });

  $("ledger-filter-type").addEventListener("change", (e) => {
    state.ledger.type = e.target.value;
    state.ledger.pageNumber = 1;
    loadAccountLedger();
  });
  $("ledger-filter-direction").addEventListener("change", (e) => {
    state.ledger.direction = e.target.value;
    state.ledger.pageNumber = 1;
    loadAccountLedger();
  });
  $("ledger-filter-start").addEventListener("change", (e) => {
    state.ledger.startDateUtc = e.target.value;
    state.ledger.pageNumber = 1;
    loadAccountLedger();
  });
  $("ledger-filter-end").addEventListener("change", (e) => {
    state.ledger.endDateUtc = e.target.value;
    state.ledger.pageNumber = 1;
    loadAccountLedger();
  });
  $("ledger-prev-btn").addEventListener("click", () => {
    if (state.ledger.pageNumber > 1) {
      state.ledger.pageNumber -= 1;
      loadAccountLedger();
    }
  });
  $("ledger-next-btn").addEventListener("click", () => {
    if (state.ledger.pageNumber < state.ledger.totalPages) {
      state.ledger.pageNumber += 1;
      loadAccountLedger();
    }
  });

  $("ref-search-form").addEventListener("submit", handleReferenceLookup);

  await refreshAllData();
});
