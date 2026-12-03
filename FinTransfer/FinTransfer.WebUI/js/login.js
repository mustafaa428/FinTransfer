/**
 * Giriş & Yeni Müşteri Kayıt Sayfası Kontrolcüsü (login.html)
 */
import { CONFIG } from "./config.js";
import { showToast } from "./ui.js";
import { login, registerCustomer, generateValidTckn, getSavedSession } from "./auth.js";

const $ = (id) => document.getElementById(id);

document.addEventListener("DOMContentLoaded", () => {
  if (getSavedSession()) {
    window.location.href = "./index.html";
    return;
  }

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

  $("login-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const email = $("login-email").value.trim();
    const password = $("login-password").value;
    const btn = $("login-submit-btn");
    btn.disabled = true;

    try {
      await login(email, password);
      window.location.href = "./index.html";
    } finally {
      btn.disabled = false;
    }
  });

  $("demo-customer-btn").addEventListener("click", async () => {
    const demo = CONFIG.DEMO_USERS.customer;
    $("login-email").value = demo.email;
    $("login-password").value = demo.password;
    await login(demo.email, demo.password);
    window.location.href = "./index.html";
  });

  $("demo-manager-btn").addEventListener("click", async () => {
    const demo = CONFIG.DEMO_USERS.manager;
    $("login-email").value = demo.email;
    $("login-password").value = demo.password;
    await login(demo.email, demo.password);
    window.location.href = "./index.html";
  });

  $("generate-tckn-btn").addEventListener("click", () => {
    $("reg-tckn").value = generateValidTckn();
    showToast({
      type: "info",
      title: "TCKN Üretildi",
      message: "11 haneli geçerli kimlik numarası forma eklendi.",
      duration: 2600
    });
  });

  $("register-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const fullName = $("reg-fullname").value.trim();
    const email = $("reg-email").value.trim();
    const identityNumber = $("reg-tckn").value.trim();
    const password = $("reg-password").value;

    if (!/^\d{11}$/.test(identityNumber)) {
      showToast({
        type: "warning",
        title: "Geçersiz TCKN",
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
});
