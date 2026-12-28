import { createApp, h, onMounted, ref } from "vue";
import { createRouter, createWebHistory, RouterLink, RouterView, useRouter } from "vue-router";
import { api, navigation } from "./api.js";
import { loadLocale } from "./i18n.js";
import { state } from "./state.js";
import { Workspace } from "./workspace.js";
import { SearchView, TemplatesView, ProfileView, AdminView } from "./portal-views.js";

const routes = [
  { path: "/", component: Workspace },
  { path: "/sites/:siteSlug/:rest(.*)*", component: Workspace },
  { path: "/search", component: SearchView },
  { path: "/templates/:templateId?", component: TemplatesView },
  { path: "/profile", component: ProfileView },
  { path: "/admin", component: AdminView },
  { path: "/:pathMatch(.*)*", redirect: "/" }
];
const router = createRouter({ history: createWebHistory(), routes, scrollBehavior: () => ({ top: 0 }) });

const App = {
  setup() {
    const collapsed = ref(sessionStorage.getItem("intranet.sidebar.collapsed") === "true");
    const locale = ref(state.locale), searchQuery = ref(""), currentUser = ref(null), navError = ref("");
    const appRouter = useRouter();
    async function setLocale(value) {
      state.locale = value; window.intranetLocale = value; sessionStorage.setItem("intranet.locale", value);
      window.labels = await loadLocale(value); document.documentElement.lang = value;
      document.documentElement.dir = /^(ar|he|fa|ur)(-|$)/i.test(value) ? "rtl" : "ltr";
    }
    async function signOut() {
      try { await api("/auth/logout", { method: "POST", body: {} }); } finally { location.assign("/login"); }
    }
    onMounted(async () => {
      await setLocale(locale.value);
      try { if (appRouter.currentRoute.value.path !== "/") state.navigation = await navigation(); } catch (e) { navError.value = e.message; }
      try { currentUser.value = await api("/api/v1/auth/me"); } catch { }
    });
    const sites = () => state.navigation?.sites ?? [];
    function siteResources(site) {
      if (router.currentRoute.value.params.siteSlug !== site.slug) return [];
      const tree = state.currentSite?.siteId === site.siteId ? state.currentSite : site;
      return ["subsites","pages","lists","libraries","apps"].flatMap(kind =>
        tree[kind].map(item => h(RouterLink, { class: "nav-link child-link", to: item.path, key: item.id },
          () => [h("small", item.type), item.title])));
    }
    return () => h("div", { class: ["shell", collapsed.value ? "sidebar-collapsed" : ""] }, [
      h("header", { class: "topbar", role: "banner" }, [
        h(RouterLink, { class: "brand", to: "/", "aria-label": "AI Intranet home" }, () => "AI Intranet"),
        h("button", { class: "icon-button menu-toggle", type: "button", "aria-label": collapsed.value ? "Expand navigation" : "Collapse navigation", "aria-expanded": String(!collapsed.value), onClick: () => { collapsed.value = !collapsed.value; sessionStorage.setItem("intranet.sidebar.collapsed", String(collapsed.value)); } }, collapsed.value ? "☰" : "×"),
        h("form", { class: "global-search", role: "search", onSubmit: event => { event.preventDefault(); appRouter.push({ path: "/search", query: { q: searchQuery.value } }); } }, [h("input", { type: "search", value: searchQuery.value, placeholder: "Search intranet", "aria-label": "Search intranet", onInput: event => searchQuery.value = event.target.value }), h("button", { class: "button", type: "submit" }, "Search")]),
        h("label", { class: "locale-control" }, [h("span", { class: "visually-hidden" }, "Language"), h("select", { value: locale.value, "aria-label": "Language", onChange: event => { locale.value = event.target.value; setLocale(locale.value); } }, [h("option", { value: "en-US" }, "English"), h("option", { value: "ar" }, "العربية")])]),
        h(RouterLink, { class: "icon-button", to: "/profile", "aria-label": "Profile and tokens", title: "Profile and tokens" }, () => currentUser.value?.name ?? "Profile"),
        (currentUser.value?.roles ?? []).includes("GlobalAdmin") ? h(RouterLink, { class: "button", to: "/admin" }, () => "Admin") : null,
        h("button", { class: "button", type: "button", onClick: signOut }, "Sign out")
      ]),
      h("aside", { class: "sidebar", "aria-label": "Site navigation", hidden: collapsed.value }, [
        h("nav", [h(RouterLink, { class: "nav-link", to: "/" }, () => "Home"), h(RouterLink, { class: "nav-link", to: "/search" }, () => "Search"), h(RouterLink, { class: "nav-link", to: "/templates" }, () => "Templates"),
          ...sites().flatMap(site => [h(RouterLink, { class: "nav-link site-link", to: `/sites/${encodeURIComponent(site.slug)}`, key: site.id }, () => site.title), ...siteResources(site)])]),
        navError.value ? h("p", { class: "error", role: "alert" }, navError.value) : null
      ]),
      h("main", { class: "main", id: "main-content", tabindex: "-1" }, [
        h(RouterView, { key: router.currentRoute.value.fullPath + locale.value })
      ]),
      h("div", { id: "toast-region", class: "toast-region", "aria-live": "polite", "aria-atomic": "true" })
    ]);
  }
};

createApp(App).use(router).mount("#app");
