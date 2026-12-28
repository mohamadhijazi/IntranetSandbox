import {api} from "./api.js";
const cache=new Map();
export async function loadLocale(locale){
  const prior=cache.get(locale);const headers=prior?.etag?{"If-None-Match":prior.etag}:{};
  try{const response=await fetch(`/api/v1/i18n/${encodeURIComponent(locale)}.json`,{headers,credentials:"same-origin"});if(response.status===304)return prior.labels;if(!response.ok)throw new Error("Translation request failed");const labels=await response.json();cache.set(locale,{labels,etag:response.headers.get("ETag")});document.documentElement.lang=locale;document.documentElement.dir=/^(ar|he|fa|ur)(-|$)/i.test(locale)?"rtl":"ltr";return labels}catch{return prior?.labels??{}}
}
export const label=(dict,key,fallback=key)=>dict[key]??fallback;
