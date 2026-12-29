import { createApp, h, ref, shallowRef, watchEffect } from "/vendor/vue/vue.esm-browser.prod.js";

const languages = [["en-US","English"],["ar","العربية"],["fr","Français"],["es","Español"]];
const themes = [["light","Light"],["dark","Dark"],["minimal","Minimal"]];
function preference(key, choices) {
  const saved = sessionStorage.getItem("intranet." + key);
  return ref(choices.some(([code]) => code === saved) ? saved : choices[0][0]);
}

export const locale = preference("locale", languages);
const theme = preference("theme", themes);
const dictionary = shallowRef({});
let generation = 0;

export function tr(key, parameters) {
  if (typeof key !== "string") return key;
  const value = Object.hasOwn(dictionary.value, key) ? dictionary.value[key] : key;
  return parameters ? value.replace(/\{(\w+)\}/g, (part, name) => parameters[name] ?? part) : value;
}

watchEffect(() => {
  const html = document.documentElement;
  html.lang = window.intranetLocale = locale.value;
  html.dir = locale.value === "ar" ? "rtl" : "ltr";
  html.dataset.theme = theme.value;
  sessionStorage.setItem("intranet.locale", locale.value);
  sessionStorage.setItem("intranet.theme", theme.value);
  document.querySelector('meta[name="theme-color"]')?.setAttribute("content",
    {light:"#112a40", dark:"#101b29", minimal:"#ffffff"}[theme.value]);
}, { flush:"sync" });

export async function loadLabels(siteId, portal = false) {
  const id = ++generation, code = locale.value;
  const fallback = "/api/v1/setup/labels/" + code;
  const url = "/api/v1/i18n/" + code + ".json" + (siteId ? "?siteId=" + encodeURIComponent(siteId) : "");
  const read = async path => {
    const response = await fetch(path, { credentials:"same-origin", cache:"no-cache" });
    if (!response.ok) throw new Error("Labels unavailable");
    return response.json();
  };
  let labels;
  try { labels = portal ? await read(url) : await read(fallback); }
  catch { labels = portal ? await read(fallback).catch(() => ({})) : {}; }
  if (id === generation) dictionary.value = labels;
}

function selector(label, setting, choices, translate) {
  return h("label", {class:"appearance-control"}, [
    h("span", tr(label)),
    h("select", {value:setting.value, "aria-label":tr(label), onChange:event => setting.value = event.target.value},
      choices.map(([code, text]) => h("option", {value:code, lang: translate ? undefined : code},
        translate ? tr(text) : text)))
  ]);
}

export const Appearance = {
  setup: () => () => h("div", {class:"appearance"}, [
    selector("Language",locale,languages,false), selector("Theme",theme,themes,true)
  ])
};

export function mountEntryPreferences() {
  createApp(Appearance).mount("#preferences");
  watchEffect(() => { loadLabels(); });
  watchEffect(() => {
    document.querySelectorAll("[data-label-key]").forEach(el => el.textContent = tr(el.dataset.labelKey));
    document.querySelectorAll("[data-aria-key]").forEach(el => el.setAttribute("aria-label",tr(el.dataset.ariaKey)));
  });
}
