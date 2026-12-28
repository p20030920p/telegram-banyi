package com.banyi.reader;

import android.os.*;
import android.webkit.WebView;
import org.json.*;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicBoolean;

// Only poll the top frame of an approved document. No JavascriptInterface, keys,
// model names, Android objects or arbitrary network callbacks are exposed to JS.
final class Reader {
    static final String DEMO="https://sample.banyi.invalid/";
    static boolean telegram(String url){
        return url!=null && (url.startsWith("https://web.telegram.org/k/") ||
               url.startsWith("https://web.telegram.org/a/"));
    }
    static String asset(android.content.Context ctx,String name){
        try(InputStream in=ctx.getAssets().open(name);ByteArrayOutputStream buf=new ByteArrayOutputStream()){
            byte[] data=new byte[8192];
            for(int n;(n=in.read(data))!=-1;)buf.write(data,0,n);
            return new String(buf.toByteArray(),StandardCharsets.UTF_8);
        }catch(IOException e){throw new IllegalStateException(e);}
    }
    private final MainActivity owner;
    private final Handler ui=new Handler(Looper.getMainLooper());
    private final WebView web;
    private final String script;
    private final HashMap<Integer,Job> active=new HashMap<>();
    private final Object lock=new Object();
    private Job running;
    private String session="";
    private int route;
    private boolean attached, pollPending, foreground;
    private int engine;
    private boolean live;
    private final Runnable tick=this::poll;
    private final class Job {
        final AtomicBoolean stop=new AtomicBoolean();
        final int id,model=engine;
        final String text,key=model>=3?owner.apiKey:"";
        final double budget=owner.budget;
        Job(int i,String t){id=i;text=t;}
        void cancel(){
            synchronized(lock){
                stop.set(true);
                if(running==this && model<3)owner.qwen.interrupt();
            }
        }
        void run(){
            synchronized(lock){
                if(stop.get())return;
                running=this;
            }
            String value="",error="未能翻译";
            try {
                value=model<3 ? owner.qwen.run(model,text,stop) :
                        owner.cloud.translate(model,key,budget,text,stop);
            } catch(IOException e) {
                if(e.getMessage()!=null && e.getMessage().matches("[\\p{IsHan}].{0,80}"))error=e.getMessage();
            } catch(LinkageError | RuntimeException e){error="翻译引擎暂不可用";}
            finally {synchronized(lock){running=null;}}
            String result=value,issue=error;
            ui.post(()-> {
                if(owner.isDestroyed())return;
                owner.refresh();
                if(active.get(id)!=this || stop.get() || !valid())return;
                active.remove(id);
                send(json("type","result","id",id,"value",result,"error",issue));
            });
        }
    }
    Reader(MainActivity a,WebView w){
        owner=a;web=w;
        String reader=asset(a,"reader.js")
            .replace("window.chrome?.webview","localChannel")
            .replace("window.chrome.webview","localChannel")
            .replace("__BANYI_CONFIG__","config");
        script=asset(a,"bridge.js").replace("__READER_SCRIPT__",reader);
    }
    private static JSONObject json(Object... vals){
        try {
            JSONObject result=new JSONObject();
            for(int i=0;i<vals.length;i+=2)result.put((String)vals[i],vals[i+1]);
            return result;
        }catch(JSONException e){throw new IllegalArgumentException(e);}
    }
    private boolean valid(){return owner.demo?DEMO.equals(web.getUrl()):telegram(web.getUrl());}
    private JSONObject preferences(){
        return json("type","preferences","sample",owner.demo,"mobile",true,"session",session,
            "route",route,"cloud",engine>=3,"large",owner.large,"enabled",live,"paused",!foreground);
    }
    private void options(){
        engine=owner.demo ? owner.local : owner.engine;
        live=owner.enabled && (engine<3 ? owner.qwen.ready(engine) : !owner.apiKey.isEmpty());
    }
    void detach(){
        attached=false;session="";pollPending=false;
        ui.removeCallbacks(tick);cancelAll();
    }
    private void cancelAll(){
        for(Job j:active.values())j.cancel();
        active.clear();owner.waiting=0;owner.failures=0;
    }
    void attach(){
        if(!valid() || !session.isEmpty())return;
        options();route++;
        String sid=UUID.randomUUID().toString();
        session=sid;
        web.evaluateJavascript(script.replace("__NATIVE_PREFERENCES__",preferences().toString()),answer->{
            if(!sid.equals(session)||!valid())return;
            attached="true".equals(answer);
            if(!attached){owner.problem="请更新 Android 系统 WebView 后刷新";owner.refresh();}
            else update();
        });
    }
    void update(){
        int before=engine;
        options();
        if(before!=engine||!live){route++;cancelAll();}
        if(!attached || !valid())return;
        send(preferences());schedule();
    }
    void resume(boolean on){
        foreground=on;
        if(!on){ui.removeCallbacks(tick);cancelAll();}
        update();
    }
    private void send(JSONObject obj){
        if(!attached || !valid())return;
        try{obj.put("session",session).put("route",route);}catch(JSONException e){return;}
        web.evaluateJavascript("window['__banyi_"+session+"']?.("+obj+")",null);
    }
    private void schedule(){
        ui.removeCallbacks(tick);
        if(!pollPending && attached && live && foreground)ui.postDelayed(tick,230);
    }
    private void poll(){
        if(!attached || !foreground || !valid() || !live || pollPending)return;
        String sid=session;
        pollPending=true;
        web.evaluateJavascript("window['__banyi_"+sid+"']?.()",reply->{
            if(!sid.equals(session))return;
            pollPending=false;
            try{
                if(!foreground || !valid() || !live || reply==null || reply.length()>1100000)return;
                JSONArray packets=new JSONArray(reply);
                for(int i=0;i<packets.length()&&i<64;i++){
                    JSONObject p=packets.getJSONObject(i);
                    if(!sid.equals(p.optString("session"))||p.optInt("route")!=route)continue;
                    int id=p.optInt("id");
                    switch(p.optString("type")){
                        case "state":
                            owner.waiting=p.optInt("waiting");owner.failures=p.optInt("failures");
                            owner.refresh();break;
                        case "translate":
                            String text=p.optString("text","");
                            if(id<=0||text.isEmpty()||text.length()>65536||active.containsKey(id)||active.size()>=2)break;
                            Job j=new Job(id,text);
                            active.put(id,j);
                            owner.pool.execute(j::run);break;
                        case "cancel":
                            Job old=active.remove(id);
                            if(old!=null)old.cancel();break;
                    }
                }
            }catch(JSONException ignored){}finally{schedule();}
        });
    }
}
