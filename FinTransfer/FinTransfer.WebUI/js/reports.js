/**
 * Raporlama ve Müşteri Hesap Yönetimi Sayfası Kontrolcüsü (reports.html)
 */
import {
  apiRequest,
  registerUnauthorizedHandler,
  registerSessionActivityHandler
} from "./api.js";
import {
  showToast,
  showConfirmModal,
  formatMoney,
  shortUuid,
  escapeHtml
} from "./ui.js";
import {
  logout,
  getSavedSession,
  clearSessionStorage,
  startSessionTimer,
  stopSessionTimer,
  resetSessionTimer
} from "./auth.js";

const state = {
  user: null,
  customerSearch: "",
  customerPage: 1,
  customers: [],
  dailyCurrency: "",
  periodicPeriod: "Daily",
  periodicCurrency: ""
};

const $ = (id) => document.getElementById(id);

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
  const fullName = state.user.fullName || "Kullanıcı";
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
}

async function loadAllReports() {
  await Promise.all([
    loadSystemOverview(),
    loadCustomersList(),
    loadDailyReport(),
    loadPeriodicReport()
  ]);
}

async function loadSystemOverview() {
  try {
    const ov = await apiRequest("/api/Reports/system-overview", { silentError: true });
    $("stat-customers").textContent = String(ov?.totalCustomers ?? 0);
    $("stat-accounts").textContent = String(ov?.totalAccounts ?? 0);
    $("stat-transactions").textContent = String(ov?.totalTransactions ?? 0);
    $("stat-active-accounts").textContent = String(ov?.activeAccounts ?? ov?.totalActiveAccounts ?? "-");
  } catch {
    // Varsayılan değerler kalır
  }
}

async function loadCustomersList() {
  const q = encodeURIComponent(state.customerSearch || "");
  try {
    const res = await apiRequest(`/api/Customers?search=${q}&pageNumber=${state.customerPage}&pageSize=10`, {
      silentError: true
    });
    const list = Array.isArray(res) ? res : res?.items || [];
    state.customers = list;
    renderCustomersTable();
  } catch {
    $("customers-tbody").innerHTML = `<tr><td colspan="4" class="empty-state">Müşteri listesi yüklenemedi.</td></tr>`;
  }
}

function renderCustomersTable() {
  const tbody = $("customers-tbody");
  if (!state.customers.length) {
    tbody.innerHTML = `<tr><td colspan="4" class="empty-state">Müşteri kaydı bulunamadı.</td></tr>`;
    return;
  }

  tbody.innerHTML = "";
  state.customers.forEach((cust) => {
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
      loadCustomerAccounts(cid, cust.fullName);
    });
    tbody.appendChild(tr);
  });
}

async function loadCustomerAccounts(customerId, customerName) {
  const box = $("selected-customer-accounts");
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
          <tbody id="cust-acc-tbody"></tbody>
        </table>
      </div>
    `;

    const tbody = box.querySelector("#cust-acc-tbody");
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
            { label: "Hesap No", value: accId },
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

        await loadCustomerAccounts(customerId, customerName);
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
  if (state.dailyCurrency) params.set("currency", state.dailyCurrency);

  try {
    const res = await apiRequest(`/api/Reports/daily-summary?${params.toString()}`, { silentError: true });
    const rows = Array.isArray(res) ? res : res?.items || [];
    const tbody = $("daily-tbody");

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
    $("daily-tbody").innerHTML = `<tr><td colspan="4" class="empty-state">Günlük rapor yüklenemedi.</td></tr>`;
  }
}

async function loadPeriodicReport() {
  const params = new URLSearchParams({ period: state.periodicPeriod });
  if (state.periodicCurrency) params.set("currency", state.periodicCurrency);

  try {
    const res = await apiRequest(`/api/Reports/periodic?${params.toString()}`, { silentError: true });
    const list = Array.isArray(res) ? res : res?.items || (res ? [res] : []);
    const box = $("periodic-summary");

    if (!list.length) {
      box.innerHTML = `<div class="text-xs muted">Periyodik özet verisi bulunamadı.</div>`;
      return;
    }

    const item = list[0];
    const curr = state.periodicCurrency || item.currency || "TRY";
    box.innerHTML = `
      <div class="metrics-grid-2">
        <div class="stat-box">
          <div class="stat-label">Periyot (${escapeHtml(state.periodicPeriod)}) Hacim</div>
          <div class="stat-value tabular-nums">${formatMoney(item.totalVolume ?? item.totalAmount ?? 0, curr)}</div>
        </div>
        <div class="stat-box">
          <div class="stat-label">Toplam İşlem Adedi</div>
          <div class="stat-value tabular-nums">${item.transactionCount ?? item.totalTransactions ?? 0}</div>
        </div>
      </div>
    `;
  } catch {
    $("periodic-summary").innerHTML = `<div class="text-xs muted">Periyodik rapor yüklenemedi.</div>`;
  }
}

document.addEventListener("DOMContentLoaded", async () => {
  const existingUser = getSavedSession();
  if (!existingUser) {
    redirectToLogin();
    return;
  }

  state.user = existingUser;
  if (!isManagerRole()) {
    window.location.href = "./index.html";
    return;
  }

  registerUnauthorizedHandler(() => redirectToLogin());
  registerSessionActivityHandler(() => resetSessionTimer());

  renderHeaderUser();
  startSessionTimer(() => redirectToLogin());

  $("btn-refresh-reports").addEventListener("click", async () => {
    await loadAllReports();
    showToast({ type: "info", title: "Güncellendi", message: "Rapor verileri yenilendi.", duration: 2200 });
  });

  $("btn-logout").addEventListener("click", async () => {
    await logout();
    redirectToLogin();
  });

  $("customer-search-form").addEventListener("submit", (e) => {
    e.preventDefault();
    state.customerSearch = $("customer-search-input").value.trim();
    state.customerPage = 1;
    loadCustomersList();
  });

  $("daily-currency").addEventListener("change", (e) => {
    state.dailyCurrency = e.target.value;
    loadDailyReport();
  });

  $("periodic-period").addEventListener("change", (e) => {
    state.periodicPeriod = e.target.value;
    loadPeriodicReport();
  });

  $("periodic-currency").addEventListener("change", (e) => {
    state.periodicCurrency = e.target.value;
    loadPeriodicReport();
  });

  await loadAllReports();
});
