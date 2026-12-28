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
 const k=__KEY__;let rows;
 try{rows=JSON.parse(localStorage.getItem(k)||'null')||__SEED__}catch{rows=__SEED__}
 const save=()=>localStorage.setItem(k,JSON.stringify(rows));
 const collection={
  getItems:async()=>JSON.parse(JSON.stringify(rows)),
  createItem:async value=>{const item={id:crypto.randomUUID?.()??String(Date.now()),...value};rows.push(item);save();return item},
  updateItem:async(id,value)=>{rows=rows.map(item=>item.id===id?{...item,...value}:item);save();return rows.find(item=>item.id===id)},
  deleteItem:async id=>{rows=rows.filter(item=>item.id!==id);save()}
 };
 window.IntranetApp={lists:collection,libraries:collection};
})();</script>
""".Replace("__KEY__", key, StringComparison.Ordinal).Replace("__SEED__", seed, StringComparison.Ordinal);
        var html = app.PublishedHtml ?? app.DraftHtml;
        var csp = "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data: blob:; media-src data: blob:; connect-src 'self'; form-action 'none'; object-src 'none'; base-uri 'none'\">";
        if (html.Contains("<head", StringComparison.OrdinalIgnoreCase))
            html = System.Text.RegularExpressions.Regex.Replace(html, "<head([^>]*)>", match => match.Value + csp + sdk, System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        else
            html = $"<!doctype html><html><head><meta charset=\"utf-8\">{csp}{sdk}</head><body>{html}</body></html>";
        return Encoding.UTF8.GetBytes(html);
    }
}
