/**
 * Uygulama Yapılandırması
 */
const currentHost = window.location.hostname || "localhost";

export const CONFIG = Object.freeze({
  API_BASE_URL: `http://${currentHost}:8090`,
  SESSION_TIMEOUT_SECONDS: 300,
  STORAGE_SESSION_KEY: "fintransfer.active_session",
  DEFAULT_PAGE_SIZE: 15,
  DEMO_USERS: {
    customer: {
      label: "Bireysel Hesap",
      email: "ahmet.yilmaz@example.com",
      password: "Test1234!",
      role: "Customer"
    },
    manager: {
      label: "Yetkili Hesap",
      email: "admin@fintransfer.com",
      password: "Admin123!",
      role: "Admin"
    }
  }
});