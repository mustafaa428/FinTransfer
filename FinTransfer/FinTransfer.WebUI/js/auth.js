/**
 * Oturum Yönetimi, Giriş, Kayıt ve 5 Dakikalık Oturum Zamanlayıcısı
 */
import { CONFIG } from "./config.js";
import { apiRequest } from "./api.js";
import { showToast } from "./ui.js";

let sessionIntervalId = null;
let remainingSeconds = CONFIG.SESSION_TIMEOUT_SECONDS;
let onLogoutCallback = null;

export function generateValidTckn() {
  const digits = [];
  digits[0] = Math.floor(Math.random() * 9) + 1;
  for (let i = 1; i < 9; i++) {
    digits[i] = Math.floor(Math.random() * 10);
  }
  const oddSum = digits[0] + digits[2] + digits[4] + digits[6] + digits[8];
  const evenSum = digits[1] + digits[3] + digits[5] + digits[7];
  digits[9] = ((oddSum * 7 - evenSum) % 10 + 10) % 10;
  const firstTenSum = digits.slice(0, 10).reduce((acc, n) => acc + n, 0);
  digits[10] = firstTenSum % 10;
  return digits.join("");
}

export function getSavedSession() {
  try {
    const raw = sessionStorage.getItem(CONFIG.STORAGE_SESSION_KEY);
    if (!raw) return null;
    return JSON.parse(raw);
  } catch {
    return null;
  }
}

export function saveSession(user) {
  sessionStorage.setItem(CONFIG.STORAGE_SESSION_KEY, JSON.stringify(user));
}

export function clearSessionStorage() {
  sessionStorage.removeItem(CONFIG.STORAGE_SESSION_KEY);
}

export function resetSessionTimer() {
  remainingSeconds = CONFIG.SESSION_TIMEOUT_SECONDS;
  renderTimerDisplay();
}

function renderTimerDisplay() {
  const pill = document.getElementById("session-timer-pill");
  const textEl = document.getElementById("session-timer-text");
  if (!pill || !textEl) return;

  const mins = Math.floor(Math.max(0, remainingSeconds) / 60);
  const secs = Math.max(0, remainingSeconds) % 60;
  textEl.textContent = `${String(mins).padStart(2, "0")}:${String(secs).padStart(2, "0")}`;

  if (remainingSeconds <= 60) {
    pill.classList.add("warning");
  } else {
    pill.classList.remove("warning");
  }
}

export function startSessionTimer(onExpire) {
  stopSessionTimer();
  onLogoutCallback = onExpire;
  remainingSeconds = CONFIG.SESSION_TIMEOUT_SECONDS;
  renderTimerDisplay();

  sessionIntervalId = setInterval(() => {
    remainingSeconds -= 1;
    renderTimerDisplay();

    if (remainingSeconds <= 0) {
      stopSessionTimer();
      showToast({
        type: "warning",
        title: "Oturum Süresi Doldu",
        message: "Oturum süreniz (5 dk) doldu, lütfen tekrar giriş yapın",
        duration: 5500
      });
      if (typeof onLogoutCallback === "function") {
        onLogoutCallback("timeout");
      }
    }
  }, 1000);
}

export function stopSessionTimer() {
  if (sessionIntervalId) {
    clearInterval(sessionIntervalId);
    sessionIntervalId = null;
  }
}

export async function login(email, password) {
  const data = await apiRequest("/api/Auth/login", {
    method: "POST",
    body: { email, password },
    successMessage: "Giriş başarılı, yönlendiriliyorsunuz..."
  });

  const normalizedUser = {
    customerId: data?.customerId || data?.id || data?.userId || "",
    fullName: data?.fullName || data?.name || email.split("@")[0],
    email: data?.email || email,
    role: data?.role || (email.toLowerCase().includes("admin") ? "Admin" : "Customer")
  };

  saveSession(normalizedUser);
  return normalizedUser;
}

export async function registerCustomer({ fullName, email, identityNumber, password }) {
  return await apiRequest("/api/Customers", {
    method: "POST",
    body: { fullName, email, identityNumber, password },
    successMessage: "Kaydınız oluşturuldu! Şimdi giriş yapabilirsiniz."
  });
}

export async function logout() {
  try {
    await apiRequest("/api/Auth/logout", {
      method: "POST",
      successMessage: "Güvenli çıkış yapıldı.",
      silentError: true
    });
  } finally {
    stopSessionTimer();
    clearSessionStorage();
  }
}
