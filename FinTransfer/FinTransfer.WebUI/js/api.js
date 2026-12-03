/**
 * Merkezi HTTP İstemcisi & Hata Yönetimi
 */
import { CONFIG } from "./config.js";
import { showToast } from "./ui.js";

let unauthorizedCallback = null;
let sessionActivityCallback = null;

export function registerUnauthorizedHandler(fn) {
  unauthorizedCallback = fn;
}

export function registerSessionActivityHandler(fn) {
  sessionActivityCallback = fn;
}

export function handleApiError(error, statusCode = 0) {
  const code = Number(statusCode || error?.statusCode || 0);
  const serverMessage = error?.message || (typeof error === "string" ? error : null);

  if (code === 401) {
    const msg = "Oturum süreniz (5 dk) doldu, lütfen tekrar giriş yapın";
    showToast({
      type: "warning",
      title: "Oturum Sonlandı",
      message: msg,
      duration: 5500
    });
    if (typeof unauthorizedCallback === "function") {
      unauthorizedCallback(msg);
    }
    return;
  }

  if (code === 403) {
    showToast({
      type: "error",
      title: "Erişim Engellendi",
      message: serverMessage || "Bu işlem için yetkiniz bulunmuyor"
    });
    return;
  }

  if (code === 429) {
    showToast({
      type: "warning",
      title: "İstek Sınırı",
      message: serverMessage || "Çok fazla istek gönderdiniz, lütfen biraz bekleyin"
    });
    return;
  }

  if (code === 0) {
    showToast({
      type: "error",
      title: "Bağlantı Hatası",
      message: serverMessage || "Sunucu bağlantısı kurulamadı."
    });
    return;
  }

  const titleMap = {
    400: "Geçersiz İstek",
    404: "Kayıt Bulunamadı",
    409: "İşlem Çakışması",
    500: "Sunucu Hatası",
    503: "Hizmet Kullanılamıyor"
  };

  showToast({
    type: "error",
    title: titleMap[code] || "İşlem Hatası",
    message: serverMessage || "İşlem sırasında beklenmeyen bir hata meydana geldi."
  });
}

function buildSuccessSummary(data, customMessage) {
  if (customMessage) {
    if (data && typeof data === "object" && data.referenceNumber) {
      return `${customMessage} (Ref: ${data.referenceNumber})`;
    }
    return customMessage;
  }
  if (data && typeof data === "object") {
    if (data.referenceNumber) return `İşlem tamamlandı. Referans No: ${data.referenceNumber}`;
    if (data.accountName) return `${data.accountName} hesabı güncellendi.`;
    if (data.fullName) return `${data.fullName} kaydı işlendi.`;
  }
  return "İşlem başarıyla tamamlandı.";
}

export async function apiRequest(endpoint, options = {}) {
  const {
    method = "GET",
    body = undefined,
    successMessage = "",
    silentSuccess = false,
    silentError = false
  } = options;

  const upperMethod = method.toUpperCase();
  const url = endpoint.startsWith("http") ? endpoint : `${CONFIG.API_BASE_URL}${endpoint}`;

  const headers = {
    Accept: "application/json"
  };

  if (body !== undefined) {
    headers["Content-Type"] = "application/json";
  }

  let response;
  try {
    response = await fetch(url, {
      method: upperMethod,
      credentials: "include",
      headers,
      body: body !== undefined ? JSON.stringify(body) : undefined
    });
  } catch (networkErr) {
    const errObj = {
      code: "NETWORK_ERROR",
      message: "Sunucuya bağlanılamadı. Lütfen bağlantınızı kontrol edin.",
      statusCode: 0,
      cause: networkErr
    };
    if (!silentError) handleApiError(errObj, 0);
    throw errObj;
  }

  let payload = null;
  const contentType = response.headers.get("content-type") || "";
  if (contentType.includes("application/json")) {
    try {
      payload = await response.json();
    } catch {
      payload = null;
    }
  } else {
    const rawText = await response.text().catch(() => "");
    if (rawText) {
      try {
        payload = JSON.parse(rawText);
      } catch {
        payload = { isSuccess: response.ok, message: rawText };
      }
    }
  }

  if (response.status === 200 && response.ok && payload && payload.isSuccess === true) {
    if (typeof sessionActivityCallback === "function") {
      sessionActivityCallback();
    }

    const resultData = payload.data !== undefined ? payload.data : true;

    if (["POST", "PUT", "PATCH"].includes(upperMethod) && !silentSuccess) {
      showToast({
        type: "success",
        title: "İşlem Başarılı",
        message: buildSuccessSummary(payload.data, successMessage)
      });
    }

    return resultData;
  }

  const errorPayload = payload?.error || {
    code: `HTTP_${response.status}`,
    message: payload?.message || payload?.title || `İşlem başarısız oldu (${response.status}).`,
    statusCode: response.status
  };

  const finalStatus = errorPayload.statusCode || response.status;
  if (!silentError) {
    handleApiError(errorPayload, finalStatus);
  }

  const err = new Error(errorPayload.message || "API Error");
  err.code = errorPayload.code;
  err.statusCode = finalStatus;
  err.details = errorPayload;
  throw err;
}

window.addEventListener("error", (event) => {
  showToast({
    type: "error",
    title: "Uygulama Hatası",
    message: event.message || "Beklenmeyen bir hata oluştu."
  });
});

window.addEventListener("unhandledrejection", (event) => {
  const reason = event.reason;
  if (reason && typeof reason === "object" && "statusCode" in reason) {
    return;
  }
  showToast({
    type: "error",
    title: "İşlem Hatası",
    message: reason?.message || String(reason || "İşlem tamamlanamadı.")
  });
});
