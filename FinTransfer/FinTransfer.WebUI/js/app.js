/**
 * FinTransfer SPA Ana Orkestrasyon Modülü
 * - Global tarayıcı hata yakalayıcıları (window error & unhandledrejection)
 * - Hesap kartları, yeni hesap açma, bakiye özetleri
 * - Para Yatır / Çek / Transfer (özel Onay Modallı)
 * - Çift Taraflı Muhasebe Defteri (Ledger) filtreleme, sayfalama ve Referans No sorgulama
 * - Admin Paneli (System Overview, Daily/Periodic Reports, Customer Search, Account Status Toggle)
 */
import { CONFIG } from "./config.js";
import {
  apiRequest,
  handleApiError,
  registerUnauthorizedHandler,
  registerSessionActivityHandler
} from "./api.js";
import {
  showToast,
  showConfirmModal,
  formatMoney,
  formatDateTime,
  shortUuid
} from "./ui.js";
import {
  login,
  logout,
  registerCustomer,
  generateValidTckn,
  getSavedSession,
  saveSession,
  clearSessionStorage,
  startSessionTimer,
  stopSessionTimer,
  resetSessionTimer
} from "./auth.js";

// --- Global Frontend Error Listeners (Hiçbir hata sessiz kalmaz) ---
window.addEventListener("error", (event) => {
  console.error("[Global Window Error]", event.error || event.message);
  showToast({
    type: "error",
    title: "Beklenmeyen Uygulama Hatası",
    message: event.message || "İstemci tarafında beklenmeyen bir hata oluştu."
  });
});

window.addEventListener("unhandledrejection", (event) => {
  const reason = event.reason;
  // apiRequest tarafından zaten yakalanmış HTTP hatalarını tekrar gösterme
  if (reason && typeof reason === "object" && "statusCode" in reason) {
    return;
  }
  console.error("[Unhandled Promise Rejection]", reason);
  showToast({
    type: "error",
    title: "Asenkron İşlem Hatası",
    message: reason?.message || String(reason || "İşlem tamamlanamadı.")
  });
});

// --- Uygulama Durumu (State) ---
const state = {
  user: null,
  accounts: [],
  selectedAccountId: null,
  activeTxTab: "deposit",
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
  },
  admin: {
    customerSearch: "",
    customerPage: 1,
    customers: [],
    dailyCurrency: "",
    periodicPeriod: "Daily",
    periodicCurrency: ""
  }
};

// --- DOM Yardımcıları ---
const $ = (id) => document.getElementById(id);

function getSelectedAccount() {
  return state.accounts.find((a) => (a.accountId || a.id) === state.selectedAccountId) || null;
}

function isAdminUser() {
  return String(state.user?.role || "").toLowerCase() === "admin";
}

// --- Görünüm Geçişleri ---
function switchToAuthView() {
  stopSessionTimer();
  clearSessionStorage();
  state.user = null;
  state.accounts = [];
  state.selectedAccountId = null;

  $("topbar").classList.add("hidden");
  $("dashboard-view").classList.add("hidden");
  $("auth-view").classList.remove("hidden");
}

async function switchToDashboardView(user) {
  state.user = user;
  $("auth-view").classList.add("hidden");
  $("topbar").classList.remove("hidden");
  $("dashboard-view").classList.remove("hidden");

  renderHeaderUser();
  startSessionTimer(() => {
    switchToAuthView();
  });

  if (isAdminUser()) {
    $("admin-section").classList.remove("hidden");
  } else {
    $("admin-section").classList.add("hidden");
  }

  await refreshDashboardData();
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
  roleBadge.textContent = state.user.role || "Customer";
  roleBadge.className = `badge ${isAdminUser() ? "badge-warning" : "badge-info"}`;
}

// --- Veri Yükleme Orkestrasyonu ---
async function refreshDashboardData() {
  if (!state.user) return;

  // Eğer customerId yoksa e-posta üzerinden veya profil endpoint'inden tamamlamayı dene
  if (!state.user.customerId && isAdminUser()) {
    try {
      const listRes = await apiRequest(`/api/Customers?search=${encodeURIComponent(state.user.email)}&pageNumber=1&pageSize=5`, {
        silentError: true
      });
      const items = Array.isArray(listRes) ? listRes : listRes?.items || [];
      const found = items.find((c) => c.email?.toLowerCase() === state.user.email.toLowerCase());
      if (found) {
        state.user.customerId = found.customerId || found.id;
        state.user.fullName = found.fullName || state.user.fullName;
        saveSession(state.user);
        renderHeaderUser();
      }
    } catch {
      // Admin'in kişisel müşteri hesabı olmayabilir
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
      // Profil alınamazsa mevcut session bilgisiyle devam et
    }

    await loadCustomerAccounts();
  } else {
    renderAccountsList();
  }

  if (isAdminUser()) {
    await loadAdminPanelData();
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
        <span>Hesap ID (UUIDv7)</span>
        <button type="button" class="copy-chip" data-copy-id="${escapeHtml(accId)}" title="Tam UUID kopyala">
          <span>${shortUuid(accId)}</span>
          <span>📋</span>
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
      title: "Pano Erişimi",
      message: `Hesap ID: ${text}`,
      duration: 4000
    });
  }
}

// --- Seçili Hesap Finansal Özeti ---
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

// --- Hızlı İşlem Merkezi (Deposit / Withdraw / Transfer) ---
function updateTransactionSourceDisplays() {
  const acc = getSelectedAccount();
  const labelText = acc
    ? `${acc.accountName} (${acc.currency}) — Bakiye: ${formatMoney(acc.balance, acc.currency)}`
    : "Lütfen sol panelden bir hesap seçin";

  $("tx-active-account-banner").textContent = labelText;

  // Transfer hedef hesap hızlı seçim dropdown'ını diğer hesaplarla doldur
  const targetSelect = $("transfer-target-select");
  if (targetSelect) {
    const currentVal = $("transfer-target-id").value;
    targetSelect.innerHTML = `<option value="">-- Kendi hesaplarımdan seç veya aşağıya UUID gir --</option>`;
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
      state.activeTxTab = target;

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
      { label: "Hesap ID", value: accId },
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
    showToast({ type: "warning", title: "Alıcı Eksik", message: "Lütfen hedef hesap UUID bilgisini girin." });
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
    message: "Çift taraflı muhasebe (Double-Entry Ledger) kaydıyla transfer başlatılacaktır. Onaylıyor musunuz?",
    amount: formatMoney(amount, acc.currency),
    details: [
      { label: "Gönderen Hesap", value: `${acc.accountName} (${shortUuid(sourceAccountId)})` },
      { label: "Alıcı Hesap ID", value: targetAccountId },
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

// --- Çift Taraflı Muhasebe Defteri (Ledger) & Referans Sorgulama ---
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
      <td colspan="7" class="empty-state">Seçili kriterlere uygun muhasebe defteri (Ledger) kaydı bulunamadı.</td>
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
        <span class="badge badge-info">${escapeHtml(tx.type || tx.transactionType || "Transaction")}</span>
      </div>
      <div class="metrics-grid-2 text-xs">
        <div><span class="muted">Tutar:</span> <strong class="tabular-nums">${formatMoney(tx.amount, tx.currency || "TRY")}</strong></div>
        <div><span class="muted">Tarih:</span> <strong>${formatDateTime(tx.createdAt)}</strong></div>
        <div><span class="muted">İşlem ID:</span> <span class="mono">${escapeHtml(tx.transactionId || tx.id || "-")}</span></div>
        <div><span class="muted">Açıklama:</span> <span>${escapeHtml(tx.description || "-")}</span></div>
      </div>
    `;
  } catch {
    box.classList.add("hidden");
  }
}

// --- Yeni Hesap Açma & Profil Güncelleme Modalları ---
function openNewAccountModal() {
  if (!state.user?.customerId) {
    showToast({
      type: "warning",
      title: "Müşteri ID Bulunamadı",
      message: "Hesap açabilmek için geçerli bir CustomerId oturumu gereklidir."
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
          <label class="form-label" for="new-acc-currency">Para Birimi (Currency)</label>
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
        <h3 class="text-lg">Müşteri Profilini Güncelle</h3>
        <button type="button" class="toast-close" id="close-profile-modal">×</button>
      </div>
      <form id="profile-update-form" class="form-grid">
        <div class="form-group">
          <label class="form-label">Müşteri ID (UUID)</label>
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

// --- Admin Görünümü (System Overview, Daily/Periodic Reports, Customers & Account Status) ---
async function loadAdminPanelData() {
  await Promise.all([
    loadSystemOverview(),
    loadAdminCustomers(),
    loadDailyReport(),
    loadPeriodicReport()
  ]);
}

async function loadSystemOverview() {
  try {
    const ov = await apiRequest("/api/Reports/system-overview", { silentError: true });
    $("admin-stat-customers").textContent = String(ov?.totalCustomers ?? 0);
    $("admin-stat-accounts").textContent = String(ov?.totalAccounts ?? 0);
    $("admin-stat-transactions").textContent = String(ov?.totalTransactions ?? 0);
    $("admin-stat-active-accounts").textContent = String(ov?.activeAccounts ?? ov?.totalActiveAccounts ?? "-");
  } catch {
    // Endpoint veri döndürmezse varsayılan değerler kalır
  }
}

async function loadAdminCustomers() {
  const q = encodeURIComponent(state.admin.customerSearch || "");
  try {
    const res = await apiRequest(`/api/Customers?search=${q}&pageNumber=${state.admin.customerPage}&pageSize=10`, {
      silentError: true
    });
    const list = Array.isArray(res) ? res : res?.items || [];
    state.admin.customers = list;
    renderAdminCustomersTable();
  } catch {
    $("admin-customers-tbody").innerHTML = `<tr><td colspan="4" class="empty-state">Müşteri listesi yüklenemedi.</td></tr>`;
  }
}

function renderAdminCustomersTable() {
  const tbody = $("admin-customers-tbody");
  if (!state.admin.customers.length) {
    tbody.innerHTML = `<tr><td colspan="4" class="empty-state">Müşteri kaydı bulunamadı.</td></tr>`;
    return;
  }

  tbody.innerHTML = "";
  state.admin.customers.forEach((cust) => {
    const cid = cust.customerId || cust.id;
    const tr = document.createElement("tr");
    tr.innerHTML = `
      <td><strong>${escapeHtml(cust.fullName || "-")}</strong></td>
      <td class="text-xs">${escapeHtml(cust.email || "-")}</td>
      <td class="mono text-xs">${shortUuid(cid)}</td>
      <td class="text-right">
        <button type="button" class="btn btn-secondary btn-sm" data-inspect-customer="${escapeHtml(cid)}">
          Hesapları Yönet
        </button>
      </td>
    `;
    tr.querySelector("[data-inspect-customer]").addEventListener("click", () => {
      loadAdminCustomerAccounts(cid, cust.fullName);
    });
    tbody.appendChild(tr);
  });
}

async function loadAdminCustomerAccounts(customerId, customerName) {
  const box = $("admin-selected-customer-accounts");
  box.classList.remove("hidden");
  box.innerHTML = `<div class="text-xs muted">Hesaplar yükleniyor...</div>`;

  try {
    const accounts = await apiRequest(`/api/Accounts/customer/${customerId}`);
    const list = Array.isArray(accounts) ? accounts : accounts?.items || [];

    if (!list.length) {
      box.innerHTML = `<div class="text-xs muted">${escapeHtml(customerName)} adına kayıtlı hesap yok.</div>`;
      return;
    }

    box.innerHTML = `
      <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:10px;">
        <strong class="text-sm">${escapeHtml(customerName)} — Hesap Durum Yönetimi</strong>
        <span class="text-xs mono muted">${shortUuid(customerId)}</span>
      </div>
      <div class="table-wrap">
        <table class="data-table">
          <thead>
            <tr>
              <th>Hesap</th>
              <th>Bakiye</th>
              <th>Durum</th>
              <th class="text-right">İşlem</th>
            </tr>
          </thead>
          <tbody id="admin-cust-acc-tbody"></tbody>
        </table>
      </div>
    `;

    const tbody = box.querySelector("#admin-cust-acc-tbody");
    list.forEach((acc) => {
      const accId = acc.accountId || acc.id;
      const isActive = String(acc.status).toLowerCase() === "active";
      const nextStatus = isActive ? "Passive" : "Active";

      const tr = document.createElement("tr");
      tr.innerHTML = `
        <td>
          <div><strong>${escapeHtml(acc.accountName)}</strong></div>
          <div class="mono text-xs muted">${shortUuid(accId)}</div>
        </td>
        <td class="tabular-nums">${formatMoney(acc.balance, acc.currency)}</td>
        <td>
          <span class="badge ${isActive ? "badge-success" : "badge-danger"}">${isActive ? "Active" : "Passive"}</span>
        </td>
        <td class="text-right">
          <button type="button" class="btn btn-sm ${isActive ? "btn-danger" : "btn-success"}">
            ${isActive ? "Pasife Al" : "Aktifleştir"}
          </button>
        </td>
      `;

      tr.querySelector("button").addEventListener("click", async () => {
        const ok = await showConfirmModal({
          title: "Hesap Durumu Güncelleme",
          message: `Bu hesabın durumunu "${nextStatus}" olarak değiştirmek istediğinize emin misiniz?`,
          details: [
            { label: "Hesap Adı", value: acc.accountName },
            { label: "Hesap ID", value: accId },
            { label: "Yeni Durum", value: nextStatus }
          ],
          confirmText: `${nextStatus} Yap`,
          type: isActive ? "danger" : "success"
        });

        if (!ok) return;

        await apiRequest(`/api/Accounts/${accId}/status`, {
          method: "PATCH",
          body: { accountId: accId, status: nextStatus },
          successMessage: `Hesap durumu ${nextStatus} olarak güncellendi.`
        });

        await loadAdminCustomerAccounts(customerId, customerName);
        await loadSystemOverview();
      });

      tbody.appendChild(tr);
    });
  } catch {
    box.innerHTML = `<div class="text-xs muted">Hesap bilgileri alınamadı.</div>`;
  }
}

async function loadDailyReport() {
  const params = new URLSearchParams({ pageNumber: "1", pageSize: "10" });
  if (state.admin.dailyCurrency) params.set("currency", state.admin.dailyCurrency);

  try {
    const res = await apiRequest(`/api/Reports/daily-summary?${params.toString()}`, { silentError: true });
    const rows = Array.isArray(res) ? res : res?.items || [];
    const tbody = $("admin-daily-tbody");

    if (!rows.length) {
      tbody.innerHTML = `<tr><td colspan="4" class="empty-state">Günlük rapor verisi bulunamadı.</td></tr>`;
      return;
    }

    tbody.innerHTML = rows
      .map(
        (r) => `
      <tr>
        <td class="tabular-nums text-xs">${escapeHtml(String(r.date || r.reportDate || "-").slice(0, 10))}</td>
        <td><span class="badge badge-neutral">${escapeHtml(r.currency || "-")}</span></td>
        <td class="text-right tabular-nums amount-credit">${formatMoney(r.totalDeposits ?? r.totalCredit ?? 0, r.currency || "TRY")}</td>
        <td class="text-right tabular-nums amount-debit">${formatMoney(r.totalWithdrawals ?? r.totalDebit ?? 0, r.currency || "TRY")}</td>
      </tr>
    `
      )
      .join("");
  } catch {
    $("admin-daily-tbody").innerHTML = `<tr><td colspan="4" class="empty-state">Günlük rapor yüklenemedi.</td></tr>`;
  }
}

async function loadPeriodicReport() {
  const params = new URLSearchParams({ period: state.admin.periodicPeriod });
  if (state.admin.periodicCurrency) params.set("currency", state.admin.periodicCurrency);

  try {
    const res = await apiRequest(`/api/Reports/periodic?${params.toString()}`, { silentError: true });
    const list = Array.isArray(res) ? res : res?.items || (res ? [res] : []);
    const box = $("admin-periodic-summary");

    if (!list.length) {
      box.innerHTML = `<div class="text-xs muted">Periyodik özet verisi bulunamadı.</div>`;
      return;
    }

    const item = list[0];
    const curr = state.admin.periodicCurrency || item.currency || "TRY";
    box.innerHTML = `
      <div class="metrics-grid-2">
        <div class="stat-box">
          <div class="stat-label">Periyot (${escapeHtml(state.admin.periodicPeriod)}) Hacim</div>
          <div class="stat-value tabular-nums">${formatMoney(item.totalVolume ?? item.totalAmount ?? 0, curr)}</div>
        </div>
        <div class="stat-box">
          <div class="stat-label">Toplam İşlem Adedi</div>
          <div class="stat-value tabular-nums">${item.transactionCount ?? item.totalTransactions ?? 0}</div>
        </div>
      </div>
    `;
  } catch {
    $("admin-periodic-summary").innerHTML = `<div class="text-xs muted">Periyodik rapor yüklenemedi.</div>`;
  }
}

// --- Auth Form Bağlantıları ---
function setupAuthEvents() {
  // Login / Register Tab geçişi
  $("show-login-tab").addEventListener("click", () => {
    $("show-login-tab").classList.add("active");
    $("show-register-tab").classList.remove("active");
    $("login-form").classList.remove("hidden");
    $("register-form").classList.add("hidden");
  });

  $("show-register-tab").addEventListener("click", () => {
    $("show-register-tab").classList.add("active");
    $("show-login-tab").classList.remove("active");
    $("register-form").classList.remove("hidden");
    $("login-form").classList.add("hidden");
  });

  // Normal Login
  $("login-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const email = $("login-email").value.trim();
    const password = $("login-password").value;
    const btn = $("login-submit-btn");
    btn.disabled = true;

    try {
      const user = await login(email, password);
      await switchToDashboardView(user);
    } finally {
      btn.disabled = false;
    }
  });

  // Tek Tıkla Demo Girişi
  $("demo-customer-btn").addEventListener("click", async () => {
    const demo = CONFIG.DEMO_USERS.customer;
    $("login-email").value = demo.email;
    $("login-password").value = demo.password;
    const user = await login(demo.email, demo.password);
    await switchToDashboardView(user);
  });

  $("demo-admin-btn").addEventListener("click", async () => {
    const demo = CONFIG.DEMO_USERS.admin;
    $("login-email").value = demo.email;
    $("login-password").value = demo.password;
    const user = await login(demo.email, demo.password);
    await switchToDashboardView(user);
  });

  // TCKN Üretici Yardımcı Buton
  $("generate-tckn-btn").addEventListener("click", () => {
    $("reg-tckn").value = generateValidTckn();
    showToast({
      type: "info",
      title: "Geçerli TCKN Üretildi",
      message: "Algoritmik doğrulamadan geçen 11 haneli test TCKN forma yerleştirildi.",
      duration: 2800
    });
  });

  // Yeni Müşteri Kaydı
  $("register-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const fullName = $("reg-fullname").value.trim();
    const email = $("reg-email").value.trim();
    const identityNumber = $("reg-tckn").value.trim();
    const password = $("reg-password").value;

    if (!/^\d{11}$/.test(identityNumber)) {
      showToast({
        type: "warning",
        title: "TCKN Format Hatası",
        message: "T.C. Kimlik Numarası 11 haneli rakamlardan oluşmalıdır."
      });
      return;
    }

    const btn = $("register-submit-btn");
    btn.disabled = true;
    try {
      await registerCustomer({ fullName, email, identityNumber, password });
      $("login-email").value = email;
      $("login-password").value = password;
      $("show-login-tab").click();
    } finally {
      btn.disabled = false;
    }
  });
}

function escapeHtml(str) {
  return String(str ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#039;");
}

// --- Başlatma (Bootstrap) ---
document.addEventListener("DOMContentLoaded", async () => {
  registerUnauthorizedHandler(() => {
    switchToAuthView();
  });

  registerSessionActivityHandler(() => {
    if (state.user) {
      resetSessionTimer();
    }
  });

  setupAuthEvents();
  setupTransactionTabs();

  // Topbar butonları
  $("btn-open-new-account").addEventListener("click", openNewAccountModal);
  $("btn-open-profile").addEventListener("click", openProfileModal);
  $("btn-refresh-all").addEventListener("click", async () => {
    await refreshDashboardData();
    showToast({ type: "info", title: "Güncellendi", message: "Hesap ve muhasebe verileri yenilendi.", duration: 2200 });
  });
  $("btn-logout").addEventListener("click", async () => {
    await logout();
    switchToAuthView();
  });

  // İşlem formları
  $("form-deposit").addEventListener("submit", handleDepositSubmit);
  $("form-withdraw").addEventListener("submit", handleWithdrawSubmit);
  $("form-transfer").addEventListener("submit", handleTransferSubmit);

  $("transfer-target-select").addEventListener("change", (e) => {
    if (e.target.value) {
      $("transfer-target-id").value = e.target.value;
    }
  });

  // Ledger filtreleri & sayfalama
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

  // Referans numarası sorgulama
  $("ref-search-form").addEventListener("submit", handleReferenceLookup);

  // Admin filtreleri
  $("admin-customer-search-form").addEventListener("submit", (e) => {
    e.preventDefault();
    state.admin.customerSearch = $("admin-customer-search-input").value.trim();
    state.admin.customerPage = 1;
    loadAdminCustomers();
  });
  $("admin-daily-currency").addEventListener("change", (e) => {
    state.admin.dailyCurrency = e.target.value;
    loadDailyReport();
  });
  $("admin-periodic-period").addEventListener("change", (e) => {
    state.admin.periodicPeriod = e.target.value;
    loadPeriodicReport();
  });
  $("admin-periodic-currency").addEventListener("change", (e) => {
    state.admin.periodicCurrency = e.target.value;
    loadPeriodicReport();
  });

  // Sayfa yenilendiğinde mevcut sessionStorage oturumu varsa geri yükle
  const existingUser = getSavedSession();
  if (existingUser) {
    await switchToDashboardView(existingUser);
  }
});
