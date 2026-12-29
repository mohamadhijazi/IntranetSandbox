import { mountEntryPreferences, tr } from "./appearance.js";
import { watchEffect } from "/vendor/vue/vue.esm-browser.prod.js";
mountEntryPreferences();
const form = document.querySelector("#login-form");
const ldapForm = document.querySelector("#ldap-form");
const error = document.querySelector("#login-error");
const options = document.querySelector("#external-providers");
const query = new URLSearchParams(location.search);

function showError(message) {
  error.dataset.labelKey = message;
  error.textContent = tr(message);
  error.hidden = false;
}

if (query.get("error") === "external") showError("External sign-in failed. Try again or use a local account.");

function destination() {
  try {
    const url = new URL(query.get("ReturnUrl") || "/", location.origin);
    if (url.origin === location.origin && !url.pathname.startsWith("//")) return url.pathname + url.search + url.hash;
  } catch { }
  return "/";
}

function chooseForm(active) {
  form.hidden = active !== form;
  ldapForm.hidden = active !== ldapForm;
  if (localButton) localButton.hidden = active === form;
  if (ldapButton) ldapButton.hidden = active === ldapForm;
}

let localButton, ldapButton;
function addOption(label, active, provider) {
  const button = document.createElement("button");
  button.type = "button";
  watchEffect(() => button.textContent = tr(label, {provider}));
  button.addEventListener("click", () => {
    error.hidden = true;
    chooseForm(active);
    active.elements.username.focus();
  });
  options.append(button);
  return button;
}

async function loadProviders() {
  const response = await fetch("/auth/providers", { cache: "no-store" });
  if (!response.ok) throw new Error();
  const providers = await response.json();
  if (!providers.length) return;
  const preferred = query.has("local") || query.has("error") ? null : providers.find(provider => provider.isDefault);
  for (const provider of providers) {
    if (provider.id === "ldap") {
      ldapButton = addOption("Use {provider}", ldapForm, provider.name);
    } else {
      const link = document.createElement("a");
      link.className = provider === preferred ? "primary" : "external";
      link.href = "/auth/external/" + encodeURIComponent(provider.id) + "?returnUrl=" + encodeURIComponent(destination());
      watchEffect(() => link.textContent = tr("Continue with {provider}", {provider:provider.name}));
      options.append(link);
    }
  }
  localButton = addOption("Use a local account", form);
  chooseForm(preferred?.id === "ldap" ? ldapForm : preferred ? null : form);
  options.hidden = false;
}
loadProviders().catch(() => showError("External sign-in options are unavailable. You can still use your local account."));

async function signIn(event) {
  event.preventDefault();
  const active = event.currentTarget;
  const button = active.querySelector("button");
  if (button.disabled) return;
  button.disabled = true;
  error.hidden = true;
  try {
    const csrf = await fetch("/auth/csrf", { cache: "no-store" });
    if (!csrf.ok) throw new Error();
    const values = new FormData(active);
    const response = await fetch(active === form ? "/auth/login" : "/auth/ldap", {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-CSRF-Token": (await csrf.json()).requestToken },
      body: JSON.stringify({ userName: values.get("username"), password: values.get("password") })
    });
    if (response.status === 401) showError("Sign-in failed. Check your username and password.");
    else if (!response.ok) throw new Error();
    else location.assign(destination());
  } catch {
    showError("Could not complete sign-in. Please try again.");
  } finally { button.disabled = false; }
}

form.addEventListener("submit", signIn);
ldapForm.addEventListener("submit", signIn);
