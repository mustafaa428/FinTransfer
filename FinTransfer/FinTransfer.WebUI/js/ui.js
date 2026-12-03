/**
 * Bildirim (Toast) ve Onay Penceresi (Confirm Modal) Bileşenleri
 */

const TOAST_ICONS = {
  success: "✓",
  error: "!",
  warning: "!",
  info: "i"
};

const TOAST_TITLES = {
  success: "İşlem Başarılı",
  error: "Hata Oluştu",
  warning: "Uyarı",
  info: "Bilgi"
};

function getToastContainer() {
  let container = document.getElementById("toast-container");
  if (!container) {
    container = document.createElement("div");
    container.id = "toast-container";
    container.className = "toast-container";
    container.setAttribute("aria-live", "polite");
    document.body.appendChild(container);
  }
  return container;
}

export function showToast({ type = "info", title, message, duration = 4500 }) {
  const container = getToastContainer();
  const safeType = TOAST_ICONS[type] ? type : "info";

  const toast = document.createElement("div");
  toast.className = `toast toast-${safeType}`;
  toast.setAttribute("role", "status");

  const iconEl = document.createElement("div");
  iconEl.className = "toast-icon";
  iconEl.textContent = TOAST_ICONS[safeType];

  const bodyEl = document.createElement("div");
  bodyEl.className = "toast-body";

  const titleEl = document.createElement("div");
  titleEl.className = "toast-title";
  titleEl.textContent = title || TOAST_TITLES[safeType];

  const msgEl = document.createElement("div");
  msgEl.className = "toast-msg";
  msgEl.textContent = message || "";

  bodyEl.appendChild(titleEl);
  if (message) bodyEl.appendChild(msgEl);

  const closeBtn = document.createElement("button");
  closeBtn.type = "button";
  closeBtn.className = "toast-close";
  closeBtn.setAttribute("aria-label", "Bildirimi kapat");
  closeBtn.textContent = "×";

  const progressEl = document.createElement("div");
  progressEl.className = "toast-progress";
  progressEl.style.animationDuration = `${duration}ms`;

  toast.appendChild(iconEl);
  toast.appendChild(bodyEl);
  toast.appendChild(closeBtn);
  toast.appendChild(progressEl);

  let closed = false;
  const dismiss = () => {
    if (closed) return;
    closed = true;
    toast.classList.add("closing");
    setTimeout(() => toast.remove(), 200);
  };

  closeBtn.addEventListener("click", dismiss);
  const timerId = setTimeout(dismiss, duration);

  toast.addEventListener("mouseenter", () => {
    clearTimeout(timerId);
    progressEl.style.animationPlayState = "paused";
  });

  toast.addEventListener("mouseleave", () => {
    progressEl.style.animationPlayState = "running";
    setTimeout(dismiss, 1800);
  });

  container.appendChild(toast);
}

export function showConfirmModal({
  title = "İşlemi Onayla",
  message = "Bu işlemi gerçekleştirmek istediğinize emin misiniz?",
  amount = null,
  details = [],
  confirmText = "Onayla",
  cancelText = "Vazgeç",
  type = "primary"
} = {}) {
  return new Promise((resolve) => {
    const backdrop = document.createElement("div");
    backdrop.className = "modal-backdrop";
    backdrop.setAttribute("role", "dialog");
    backdrop.setAttribute("aria-modal", "true");

    const card = document.createElement("div");
    card.className = "modal-card";

    const header = document.createElement("div");
    header.className = "modal-header";

    const titleEl = document.createElement("h3");
    titleEl.className = "text-lg";
    titleEl.textContent = title;

    const closeX = document.createElement("button");
    closeX.type = "button";
    closeX.className = "toast-close";
    closeX.textContent = "×";

    header.appendChild(titleEl);
    header.appendChild(closeX);
    card.appendChild(header);

    const msgEl = document.createElement("p");
    msgEl.className = "muted text-sm";
    msgEl.textContent = message;
    card.appendChild(msgEl);

    if (amount) {
      const amountBox = document.createElement("div");
      amountBox.className = "modal-amount-box";
      const amountLabel = document.createElement("div");
      amountLabel.className = "text-xs muted";
      amountLabel.textContent = "İŞLEM TUTARI";
      const amountVal = document.createElement("div");
      amountVal.className = "modal-amount-value tabular-nums";
      amountVal.textContent = amount;
      amountBox.appendChild(amountLabel);
      amountBox.appendChild(amountVal);
      card.appendChild(amountBox);
    }

    if (Array.isArray(details) && details.length > 0) {
      const metaList = document.createElement("div");
      metaList.className = "modal-meta-list";
      details.forEach(({ label, value }) => {
        const row = document.createElement("div");
        row.className = "modal-meta-row";
        const l = document.createElement("span");
        l.className = "muted";
        l.textContent = label;
        const v = document.createElement("strong");
        v.className = "mono";
        v.style.wordBreak = "break-all";
        v.style.textAlign = "right";
        v.textContent = value;
        row.appendChild(l);
        row.appendChild(v);
        metaList.appendChild(row);
      });
      card.appendChild(metaList);
    }

    const actions = document.createElement("div");
    actions.className = "modal-actions";

    const cancelBtn = document.createElement("button");
    cancelBtn.type = "button";
    cancelBtn.className = "btn btn-secondary";
    cancelBtn.textContent = cancelText;

    const confirmBtn = document.createElement("button");
    confirmBtn.type = "button";
    const btnVariant = type === "danger" ? "btn-danger" : type === "success" ? "btn-success" : "btn-primary";
    confirmBtn.className = `btn ${btnVariant}`;
    confirmBtn.textContent = confirmText;

    actions.appendChild(cancelBtn);
    actions.appendChild(confirmBtn);
    card.appendChild(actions);
    backdrop.appendChild(card);
    document.body.appendChild(backdrop);

    confirmBtn.focus();

    let settled = false;
    const cleanup = (result) => {
      if (settled) return;
      settled = true;
      document.removeEventListener("keydown", onKeyDown);
      backdrop.remove();
      resolve(result);
    };

    const onKeyDown = (e) => {
      if (e.key === "Escape") cleanup(false);
    };

    document.addEventListener("keydown", onKeyDown);
    cancelBtn.addEventListener("click", () => cleanup(false));
    closeX.addEventListener("click", () => cleanup(false));
    confirmBtn.addEventListener("click", () => cleanup(true));
    backdrop.addEventListener("click", (e) => {
      if (e.target === backdrop) cleanup(false);
    });
  });
}

export function formatMoney(amount, currency = "TRY") {
  const numeric = Number(amount ?? 0);
  try {
    return new Intl.NumberFormat("tr-TR", {
      style: "currency",
      currency: currency || "TRY",
      minimumFractionDigits: 2,
      maximumFractionDigits: 2
    }).format(numeric);
  } catch {
    return `${numeric.toFixed(2)} ${currency || ""}`.trim();
  }
}

export function formatDateTime(isoString) {
  if (!isoString) return "-";
  const date = new Date(isoString);
  if (Number.isNaN(date.getTime())) return String(isoString);
  return new Intl.DateTimeFormat("tr-TR", {
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit"
  }).format(date);
}

export function shortUuid(uuid) {
  if (!uuid || typeof uuid !== "string") return "-";
  if (uuid.length <= 14) return uuid;
  return `${uuid.slice(0, 8)}...${uuid.slice(-4)}`;
}

export function escapeHtml(str) {
  return String(str ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#039;");
}
