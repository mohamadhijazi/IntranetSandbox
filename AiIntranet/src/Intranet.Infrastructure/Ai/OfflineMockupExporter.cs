using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Intranet.Domain.Entities;

namespace Intranet.Infrastructure.Ai;

public static class OfflineMockupExporter
{
    private static readonly JsonSerializerOptions SafeJson = new() { Encoder = JavaScriptEncoder.Default };

    public static byte[] Create(CustomApp app, IReadOnlyList<JsonElement>? sampleRows = null)
    {
        var id = new string(app.Id.ToString("N").Where(char.IsAsciiLetterOrDigit).ToArray());
        var key = JsonSerializer.Serialize($"intranet_mockup_{id}", SafeJson);
        var seed = JsonSerializer.Serialize(sampleRows ?? [], SafeJson);
        var sdk = """
<script>(()=>{
 const k=__KEY__,seed=__SEED__,cache=new Map();
 function rows(key){
  if(!cache.has(key)){
   let initial;
   try{initial=JSON.parse(localStorage.getItem(k+'_'+key)||'null')}catch{}
   cache.set(key,Array.isArray(initial)?initial:structuredClone(seed));
  }
  return cache.get(key);
 }
 function save(key){try{localStorage.setItem(k+'_'+key,JSON.stringify(rows(key)))}catch{}}
 const id=()=>crypto.randomUUID?.()??String(Date.now());
 const collection={
  getItems:async(key,{skip=0,take=100}={})=>structuredClone(rows(key).slice(skip,skip+take)),
  createItem:async(key,fields)=>{const item={id:id(),fields,status:"Draft"};rows(key).push(item);save(key);return {...item,publishStatus:item.status}},
  updateItem:async(key,itemId,fields)=>{const item=rows(key).find(i=>i.id===itemId);Object.assign(item,{fields,status:"Draft"});save(key);return {...item,publishStatus:item.status}},
  publishItem:async(key,itemId)=>{const item=rows(key).find(i=>i.id===itemId);item.status="Published";save(key);return {...item,publishStatus:item.status}},
  deleteItem:async(key,itemId)=>{cache.set(key,rows(key).filter(i=>i.id!==itemId));save(key)}
 };
 const offline=async()=>{throw new Error("This action requires a connected site.")};
 window.IntranetApp={lists:collection,catalog:async()=>({lists:[],libraries:[]}),
  libraries:{getItems:collection.getItems,upload:async(key,file,fields={})=>{
   const item={id:id(),fileName:file.name,fields,folderPath:"/",sizeBytes:file.size,status:"Draft"};
   rows(key).push(item);save(key);return {...item,itemId:item.id}
  }},
  connectors:{list:async()=>[],invoke:offline},
  jobs:{list:async()=>[],history:async()=>[],create:offline,run:offline,pause:offline,resume:offline,cancel:offline,retry:offline,remove:offline}
 };
})();</script>
""".Replace("__KEY__", key, StringComparison.Ordinal).Replace("__SEED__", seed, StringComparison.Ordinal);
        var html = app.PublishedHtml ?? app.DraftHtml;
        var csp = "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data: blob:; media-src data: blob:; connect-src 'none'; form-action 'none'; object-src 'none'; base-uri 'none'\">";
        if (html.Contains("<head", StringComparison.OrdinalIgnoreCase))
            html = System.Text.RegularExpressions.Regex.Replace(html, "<head([^>]*)>", match => match.Value + csp + sdk, System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        else
            html = $"<!doctype html><html><head><meta charset=\"utf-8\">{csp}{sdk}</head><body>{html}</body></html>";
        return Encoding.UTF8.GetBytes(html);
    }
}
