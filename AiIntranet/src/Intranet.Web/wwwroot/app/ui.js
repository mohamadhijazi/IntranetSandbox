import { h } from "vue";
import { RouterLink } from "vue-router";

export const titleCase = value => value.replace(/([a-z])([A-Z])/g, "$1 $2").replace(/^./, s => s.toUpperCase());
export const link = (to, label, cls = "") => h(RouterLink, { to, class: cls }, () => label);
export const button = (label, onClick, cls = "", disabled = false) =>
  h("button", { type: "button", onClick, class: "button " + cls, disabled }, label);
export const save = (label, busy) => h("button", { class: "button primary", disabled: busy, type: "submit" }, busy ? "Saving…" : label);
export const alert = message => message && h("p", { class: "error", role: "alert" }, message);
export const note = message => h("p", { class: "muted" }, message);
export const row = (...items) => h("div", { class: "toolbar" }, items);
export const grid = (...items) => h("div", { class: "controls" }, items);
export const control = (label, element) => h("label", { class: "control" }, [h("span", label), element]);
export const field = (model, key, label, props = {}) => control(label, h(props.rows ? "textarea" : "input", {
  value: model[key] ?? "", onInput: event => {
    const value = event.target.value;
    model[key] = props.type === "number" ? value === "" ? null : Number(value) : value;
  }, ...props
}));
export const check = (model, key, label, disabled = false) => h("label", { class: "check" }, [
  h("input", { type: "checkbox", disabled, checked: !!model[key], onChange: e => model[key] = e.target.checked }), label
]);
export const select = (model, key, label, choices, onChange, required = true) =>
  control(label, h("select", { value: model[key] ?? "", required, onChange: e => {
    model[key] = e.target.value;
    onChange?.(model[key]);
  } }, [
    h("option", { value: "" }, "Choose…"),
    ...choices.map(c => Array.isArray(c) ? h("option", { value: c[0] }, c[1]) : h("option", { value: c }, titleCase(c)))
  ]));
export const split = text => String(text ?? "").split(/[,\n]/).map(v => v.trim()).filter(Boolean);
export const form = (submit, children) => h("form", { class: "card editor", onSubmit: e => { e.preventDefault(); submit(); } }, children);
export function table(labels, rows) {
  return h("div", { class: "table-scroll" }, h("table", { class: "data-table" }, [
    h("thead", h("tr", labels.map(label => h("th", { scope: "col" }, label)))),
    h("tbody", rows.map(values => h("tr", values.map((v,i) => h("td", { "data-label": labels[i] }, v)))))
  ]));
}
