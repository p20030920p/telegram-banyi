using System.IO;
using System.Text;
using System.Text.Json;
using Path=System.IO.Path;
namespace Banyi;

public partial class MainWindow
{
    // Optional developer check against the public stylesheets of Web K and Web A.
    // It only runs in the offline demo, using invented posts, without a Telegram account.
    private async Task VerifyStylesAsync()
    {
        if (!test || current!=demo || demo==null) throw new InvalidOperationException("sample only");
        var root=Path.Combine(LocalTranslator.Root,".build","reference");
        if (!File.Exists(Path.Combine(root,"k-layout.css"))) return;
        var web=demo.Core;
        const string fixture="""
            ((isK,styleText)=>{
              const sheet=new CSSStyleSheet();
              document.querySelector('style')?.remove();
              document.documentElement.className=isK?'no-touch night':'';
              const css=new TextDecoder().decode(Uint8Array.from(atob(styleText),c=>c.charCodeAt(0)));
              const tail="html,body{height:100%;width:100%;margin:0;background:"+(isK?"#142637":"#d5ead9")+";}"+
              "body{display:block;position:static;font-family:Segoe UI,Microsoft YaHei,sans-serif;--primary-text-color:#f2f5ff;--message-background-color:#223549;--message-out-background-color:#31557E;--message-primary-color:#80cef6;--message-out-primary-color:#75f1d0;--message-time-color:#99b0c4;--message-out-time-color:#97d9cc;--message-incoming-background:#fff;--message-incoming-text:#162a37;--color-text-meta:#637687;--message-text-size:16px;--message-outgoing-background:#dcf9d2;--message-outgoing-text:#122b1f;--color-primary:#1a81be}"+
              "#layoutHistory{width:min(500px,94%);margin:auto;padding:26px 15px;height:100%;position:relative;top:auto;left:auto;overflow-x:hidden;overflow-y:auto;mask:none;}"+
              "#layoutHistory .bubble,#layoutHistory .Message{margin-bottom:14px;max-width:100%;width:100%}"+
              "#layoutHistory .Message .message-content{background:var(--message-background);padding:8px 14px;max-width:365px;line-height:1.3125;color:var(--message-text);border-radius:12px;}"+
              "#layoutHistory .bubble .message{color:var(--primary-text-color)}";
              sheet.replaceSync(css+tail);
              document.adoptedStyleSheets=[sheet];
              const view=document.createElement('div');view.id='layoutHistory';view.className=isK?'bubbles bubbles-scrollable':'MessageList';
              document.body.replaceChildren(view);
              const lines=['Thanks!','Where are you now?','明日は駅の北口で会いましょう。','Сегодня вечером у нас встреча в библиотеке.','Did you receive the document I sent this morning? Please review it before tomorrow’s meeting.'];
              for(const [i,src] of lines.entries()) {
                const row=document.createElement('div');
                row.className=isK?'bubble group-first group-last '+(i===1?'is-out':'is-in'):'Message message-list-item open first-in-group last-in-group allow-selection '+(i===1?'own':'');
                row.dataset[isK?'mid':'messageId']=String(800+i);
                row.innerHTML=isK?'<div class="bubble-content-wrapper"><div class="bubble-content"><div class="message spoilers-container"><div style="display:contents"><span class="translatable-message"></span></div><span class="time"><span>19:20</span><span class="time-inner">19:20</span></span><span class="clearfix"></span></div></div></div>':'<div class="message-content-wrapper"><div class="message-content has-solid-background"><div class="content-inner"><div class="text-content clearfix with-meta" dir="auto"><span class="translatable-message"></span><span class="MessageMeta"><span class="message-time">19:20</span></span></div></div></div></div>';
                row.querySelector('.translatable-message').textContent=src;
                view.append(row);
              }
              return true;
            })
            """;
        foreach (var kind in new []{"k","a"})
        {
            var css=File.ReadAllText(Path.Combine(root,kind+"-layout.css"));
            if (kind=="a")
            {
                var extra=Directory.GetFiles(root,"useConnection*.css").FirstOrDefault();
                if (extra==null) continue;
                css+="\n"+File.ReadAllText(extra);
            }
            var data=Convert.ToBase64String(Encoding.UTF8.GetBytes(css));
            var result=await web.ExecuteScriptAsync(fixture+"("+(kind=="k"?"true":"false")+","+JsonSerializer.Serialize(data)+")");
            Check(result=="true","Web "+kind+" styles loaded for synthetic chat");
            await WaitDemo("document.querySelectorAll('#layoutHistory [data-banyi-line=ok]').length===5",
                "Web "+kind+" styled chat translated",45);
            await CaptureAsync("layout-"+kind);
            await WaitDemo("[...document.querySelectorAll('#layoutHistory [data-banyi-line]')].every(h=>h.shadowRoot.querySelector('.line').checkVisibility({opacityProperty:true,visibilityProperty:true}))",
                "Web "+kind+" styled translations visibly rendered");
            var overlap=await web.ExecuteScriptAsync("""
                (()=>{
                  const boxes=[...document.querySelectorAll('#layoutHistory [data-banyi-line]')];
                  return boxes.filter(host=>{
                    const r=host.parentElement.querySelector('.time-inner,.MessageMeta').getBoundingClientRect();
                    const text=host.shadowRoot.querySelector('.line').lastChild,range=new Range();range.selectNodeContents(text);
                    return [...range.getClientRects()].some(a=>a.bottom>r.top+2 && a.top<r.bottom-2 && a.right>r.left+1 && a.left<r.right-1);
                  }).length;
                })()
                """);
            Check(overlap=="0","Web "+kind+" no text/time overlap ("+overlap+")");
        }
    }
}
