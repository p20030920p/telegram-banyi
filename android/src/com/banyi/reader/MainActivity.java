package com.banyi.reader;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.*;
import android.text.*;
import android.view.*;
import android.view.inputmethod.EditorInfo;
import android.webkit.*;
import android.widget.*;
import java.util.concurrent.*;
import java.util.Locale;

public final class MainActivity extends Activity {
    private static final int GREEN=0xff107563, INK=0xff173932, MUTED=0xff57756d;
    private static final String K="https://web.telegram.org/k/",A="https://web.telegram.org/a/";
    private static final int IMPORT=71;
    final ExecutorService pool=Executors.newSingleThreadExecutor();
    QwenEngine qwen;
    Cloud cloud;
    Reader reader;
    int engine,local,waiting,failures;
    double budget;
    String apiKey="",problem="";
    boolean enabled,demo,large;
    private SharedPreferences prefs;
    private WebView web;
    private TextView title,status,extra;
    private Switch toggle;
    private int importing=-1,pct,requested=-1;
    private boolean foreground,usingA;
    private AlertDialog sheet;
    private int dp(int n){return Math.round(getResources().getDisplayMetrics().density*n);}
    private LinearLayout stack(boolean horizontal){
        LinearLayout l=new LinearLayout(this);
        l.setOrientation(horizontal?LinearLayout.HORIZONTAL:LinearLayout.VERTICAL);
        l.setGravity(horizontal?Gravity.CENTER_VERTICAL:Gravity.START);
        return l;
    }
    private TextView text(String s,int size,int color,boolean bold){
        TextView t=new TextView(this);
        t.setText(s);t.setTextSize(size);t.setTextColor(color);t.setGravity(Gravity.CENTER_VERTICAL);
        if(bold)t.setTypeface(Typeface.DEFAULT,Typeface.BOLD);
        return t;
    }
    private GradientDrawable shape(int color,int r){
        GradientDrawable g=new GradientDrawable();g.setColor(color);g.setCornerRadius(dp(r));return g;
    }
    private TextView button(String s,boolean solid,View.OnClickListener click){
        TextView t=text(s,15,solid?Color.WHITE:GREEN,true);
        t.setGravity(Gravity.CENTER);t.setPadding(dp(13),dp(10),dp(13),dp(10));
        t.setMinHeight(dp(46));t.setBackground(shape(solid?GREEN:0xffe6f4f0,13));t.setOnClickListener(click);
        return t;
    }
    private void toast(String msg){Toast.makeText(this,msg,Toast.LENGTH_LONG).show();}
    @Override public void onCreate(Bundle state){
        super.onCreate(state);
        prefs=getSharedPreferences("reader",MODE_PRIVATE);
        apiKey=Vault.read(prefs);budget=Double.parseDouble(prefs.getString("budget","1"));
        local=prefs.getInt("local",0);engine=prefs.getInt("engine",local);
        enabled=prefs.getBoolean("enabled",true);large=prefs.getBoolean("large",false);
        if(engine>=3 && apiKey.isEmpty())engine=local;
        usingA=prefs.getBoolean("a",true);
        qwen=new QwenEngine(this);cloud=new Cloud(getApplicationContext());
        ActivityManager.MemoryInfo memory=new ActivityManager.MemoryInfo();
        getSystemService(ActivityManager.class).getMemoryInfo(memory);
        if(!prefs.contains("local") && memory.totalMem<=4L*1024*1024*1024 && qwen.bundled(2)){
            local=2;
            if(engine<3)engine=local;
        }
        if(!qwen.ready(local)&&!qwen.bundled(local)){
            for(int n:new int[]{0,2,1})if(qwen.bundled(n)||qwen.ready(n)){
                local=n;if(engine<3)engine=n;break;
            }
        }
        prefs.edit().putInt("local",local).apply();
        if(state!=null)requested=state.getInt("requested",-1);
        LinearLayout root=stack(false);root.setBackgroundColor(Color.WHITE);
        if(Build.VERSION.SDK_INT>=30){
            getWindow().setDecorFitsSystemWindows(false);
            root.setOnApplyWindowInsetsListener((v,i)->{
                android.graphics.Insets in=i.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.ime()|WindowInsets.Type.displayCutout());
                v.setPadding(in.left,in.top,in.right,in.bottom);return WindowInsets.CONSUMED;
            });
        }
        getWindow().setStatusBarColor(Color.WHITE);getWindow().setNavigationBarColor(Color.WHITE);
        getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR|View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        LinearLayout bar=stack(true);bar.setPadding(dp(10),dp(6),dp(8),dp(6));
        ImageView mark=new ImageView(this);mark.setImageResource(R.drawable.mark);mark.setContentDescription("伴译设置");
        mark.setOnClickListener(v->settings());bar.addView(mark,dp(38),dp(38));
        LinearLayout info=stack(false);info.setPadding(dp(9),0,dp(3),0);
        title=text("",15,INK,true);status=text("",12,MUTED,false);
        for(TextView t:new TextView[]{title,status}){t.setSingleLine();t.setEllipsize(TextUtils.TruncateAt.END);info.addView(t);}
        info.setOnClickListener(v->settings());
        bar.addView(info,new LinearLayout.LayoutParams(0,-2,1));
        toggle=new Switch(this);toggle.setChecked(enabled);toggle.setContentDescription("自动翻译");
        toggle.setMinHeight(dp(48));toggle.setThumbTintList(colors(GREEN,0xffaebdb9));
        toggle.setTrackTintList(colors(0xff9ddbd0,0xffdfe9e6));bar.addView(toggle);
        extra=button("选项",false,v->{if(demo)open(false);else settings();});
        extra.setTextSize(13);extra.setPadding(dp(9),dp(6),dp(9),dp(6));
        LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(-2,-2);lp.leftMargin=dp(8);bar.addView(extra,lp);
        root.addView(bar,-1,-2);View line=new View(this);line.setBackgroundColor(0xffe3ecea);root.addView(line,-1,dp(1));
        web=new WebView(this);root.addView(web,new LinearLayout.LayoutParams(-1,0,1));setContentView(root);
        reader=new Reader(this,web);
        toggle.setOnCheckedChangeListener((btn,on)->{
            enabled=on;prefs.edit().putBoolean("enabled",on).apply();
            reader.update();refresh();
            if(on)prepare();
        });
        configureWeb();
        if(Build.VERSION.SDK_INT>=33)getOnBackInvokedDispatcher().registerOnBackInvokedCallback(0,this::back);
        open(state!=null ? state.getBoolean("demo") : !prefs.getBoolean("opened",false));
    }
    private android.content.res.ColorStateList colors(int on,int off){
        return new android.content.res.ColorStateList(new int[][]{{android.R.attr.state_checked},{}},new int[]{on,off});
    }
    @SuppressWarnings("SetJavaScriptEnabled")
    private void configureWeb(){
        WebSettings s=web.getSettings();
        s.setJavaScriptEnabled(true);s.setDomStorageEnabled(true);s.setDatabaseEnabled(true);
        s.setAllowFileAccess(false);s.setAllowContentAccess(false);s.setGeolocationEnabled(false);
        s.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        s.setJavaScriptCanOpenWindowsAutomatically(false);
        s.setSupportMultipleWindows(true);
        web.setWebChromeClient(new WebChromeClient());
        CookieManager.getInstance().setAcceptThirdPartyCookies(web,false);
        web.setWebViewClient(new WebViewClient(){
            @Override public boolean shouldOverrideUrlLoading(WebView w,WebResourceRequest r){
                if(!r.isForMainFrame())return false;
                String url=r.getUrl().toString();
                if(!demo&&(Reader.telegram(url)||url.equals("https://web.telegram.org/")))return false;
                if(r.hasGesture() && "https".equals(r.getUrl().getScheme()) && r.getUrl().getHost()!=null){
                    Uri u=r.getUrl();
                    new AlertDialog.Builder(MainActivity.this).setTitle("在浏览器打开链接？")
                        .setMessage(u.getHost()).setNegativeButton("取消",null).setPositiveButton("打开",(d,x)->{
                            try{startActivity(new Intent(Intent.ACTION_VIEW,u));}
                            catch(ActivityNotFoundException e){toast("没有可用的浏览器");}
                        }).show();
                }
                return true;
            }
            @Override public void onPageStarted(WebView w,String url,Bitmap favicon){
                reader.detach();problem="";refresh();
            }
            @Override public void onPageFinished(WebView w,String url){
                if(!demo && !Reader.telegram(w.getUrl()))return;
                reader.attach();
            }
            @Override public void onReceivedError(WebView w,WebResourceRequest req,WebResourceError e){
                if(req.isForMainFrame()){reader.detach();problem="网页加载失败 · 点选项重试";refresh();}
            }
        });
    }
    private void open(boolean sample){
        demo=sample;reader.detach();problem="";web.stopLoading();
        extra.setText(sample?"进入聊天":"选项");refresh();
        if(sample)web.loadDataWithBaseURL(Reader.DEMO,Reader.asset(this,"example.html"),"text/html","UTF-8",Reader.DEMO);
        else {prefs.edit().putBoolean("opened",true).apply();web.loadUrl(usingA?A:K);}
        prepare();
    }
    private void back(){
        if(demo)open(false);
        else if(web.canGoBack()){
            WebBackForwardList list=web.copyBackForwardList();
            int idx=list.getCurrentIndex()-1;
            if(idx>=0&&Reader.telegram(list.getItemAtIndex(idx).getUrl()))web.goBack();
            else moveTaskToBack(true);
        } else moveTaskToBack(true);
    }
    @Override public void onBackPressed(){back();}
    @Override protected void onResume(){
        super.onResume();foreground=true;web.onResume();
        if(sheet==null)reader.resume(true);
    }
    @Override protected void onPause(){
        foreground=false;reader.resume(false);web.onPause();
        CookieManager.getInstance().flush();super.onPause();
    }
    @Override protected void onStop(){
        super.onStop();
        pool.execute(qwen::close);
    }
    @Override protected void onDestroy(){
        reader.detach();pool.execute(qwen::close);pool.shutdown();
        ((ViewGroup)web.getParent()).removeView(web);web.destroy();
        super.onDestroy();
    }
    @Override protected void onSaveInstanceState(Bundle out){
        super.onSaveInstanceState(out);out.putBoolean("demo",demo);out.putInt("requested",requested);
    }
    void refresh(){
        int n=demo?local:engine;
        String name=n<3?QwenEngine.NAMES[n]:n==3?"DeepSeek Flash":"DeepSeek Pro";
        title.setText(name+"  ▾");
        String base=n<3?"本机离线":"今日预估 "+cloud.today();
        String sub=!problem.isEmpty()?problem:importing!=-1?"正在校验模型  "+pct+"%":
            !enabled?"自动翻译已关闭":n<3&&!qwen.ready(n)?"点模型名导入 GGUF":
            base+(waiting>0?" · 待译 "+waiting:failures>0?" · "+failures+" 条待重试":n<3?" · 简体中文":"");
        status.setText(sub);status.setTextColor(problem.isEmpty()?MUTED:0xff9d4228);
    }
    private void prepare(){
        int n=demo?local:engine;
        if(enabled && n<3 && importing==-1 && !qwen.ready(n)&&qwen.bundled(n))install(n,null);
    }
    private void install(int which,Uri source){
        if(importing!=-1){toast("请等待当前模型校验完成");return;}
        importing=which;problem="";pct=0;refresh();
        pool.execute(()->{
            boolean done=false;
            try {
                qwen.install(which,source,p->runOnUiThread(()->{
                    if(!isDestroyed()){pct=p;refresh();}
                }));
                done=true;
            }catch(Exception ignored){}
            boolean ok=done;
            runOnUiThread(()->{
                if(isDestroyed())return;
                importing=-1;
                if(ok){
                    if(source!=null){select(which);toast("已启用 "+QwenEngine.NAMES[which]);}
                    else {reader.update();prepare();}
                } else {
                    problem="校验失败 · 检查空间与模型文件";
                    toast("请检查剩余空间和模型版本\n"+QwenEngine.FILES[which]);
                }
                refresh();
            });
        });
    }
    private void select(int which){
        if(which<3)local=which;
        engine=which;
        prefs.edit().putInt("engine",engine).putInt("local",local).apply();
        problem="";reader.update();refresh();pool.execute(qwen::close);
        if(demo && which>=3)open(false);
        else prepare();
    }
    private void chooseFile(int n){
        if(importing!=-1){toast("请等待当前模型校验完成");return;}
        new AlertDialog.Builder(this).setTitle("导入本地小模型")
            .setMessage("请选择以下文件。伴译会校验 SHA-256，验证通过后直接切换。\n\n"+QwenEngine.FILES[n])
            .setNegativeButton("取消",null).setPositiveButton("选择文件",(dialog,x)->{
                requested=n;
                try{startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT)
                    .addCategory(Intent.CATEGORY_OPENABLE).setType("*/*"),IMPORT);}
                catch(ActivityNotFoundException e){toast("请启用系统文件管理器");}
            }).show();
    }
    @Override protected void onActivityResult(int code,int result,Intent intent){
        super.onActivityResult(code,result,intent);
        if(code==IMPORT && result==RESULT_OK && requested>=0 && intent!=null && intent.getData()!=null &&
            "content".equals(intent.getData().getScheme()))install(requested,intent.getData());
        requested=-1;
    }
    private void label(LinearLayout panel,String value,boolean section){
        TextView t=text(value,section?15:13,section?INK:MUTED,section);
        t.setPadding(0,dp(section?14:6),0,dp(section?8:7));t.setLineSpacing(dp(2),1);
        panel.addView(t,-1,-2);
    }
    private void choice(LinearLayout panel,String name,String note,boolean chosen,View.OnClickListener action){
        LinearLayout row=stack(true);row.setPadding(dp(13),dp(10),dp(13),dp(10));
        row.setBackground(shape(chosen?0xffe4f5ef:0xfff3f6f5,14));
        LinearLayout info=stack(false);info.addView(text(name,15,chosen?GREEN:INK,true));info.addView(text(note,12,MUTED,false));
        row.addView(info,new LinearLayout.LayoutParams(0,-2,1));
        row.addView(text(chosen?"正在用":"›",chosen?12:24,GREEN,true));
        row.setOnClickListener(action);
        LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(-1,-2);lp.bottomMargin=dp(6);
        panel.addView(row,lp);
    }
    private void showSheet(LinearLayout panel){
        ScrollView scroll=new ScrollView(this);scroll.addView(panel);panel.setPadding(dp(20),dp(18),dp(20),dp(18));
        sheet=new AlertDialog.Builder(this).setView(scroll).create();
        reader.resume(false);
        sheet.setOnDismissListener(d->{sheet=null;if(foreground && !isDestroyed())reader.resume(true);});
        sheet.show();
        Window win=sheet.getWindow();
        win.setBackgroundDrawable(shape(Color.WHITE,22));
        win.setLayout(Math.min(dp(450),getResources().getDisplayMetrics().widthPixels-dp(20)),-2);
        win.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE|WindowManager.LayoutParams.SOFT_INPUT_STATE_HIDDEN);
    }
    private void heading(LinearLayout panel,String name){
        LinearLayout row=stack(true);
        row.addView(text(name,21,INK,true),new LinearLayout.LayoutParams(0,-2,1));
        row.addView(button("关闭",false,v->sheet.dismiss()));panel.addView(row,-1,-2);
    }
    private void settings(){
        if(sheet!=null)return;
        LinearLayout p=stack(false);heading(p,"翻译设置");
        label(p,"本机 Qwen",true);
        for(int i:new int[]{0,2,1}){
            final int n=i;
            String detail=i==0?"均衡 · 1.11 GB":i==2?"省内存 · 397 MB":"较高内存占用 · 2.50 GB";
            boolean ready=qwen.ready(i)||qwen.bundled(i);
            choice(p,QwenEngine.NAMES[n],detail+(ready?" · 本机可用":" · 导入 GGUF"),ready && (demo?local:engine)==i,v->{
                sheet.dismiss();
                if(ready)select(n);else chooseFile(n);
            });
        }
        label(p,"只在手机上翻译，失败时也不会切到云端。内存较小或翻译较慢时，建议选 0.6B。",false);
        label(p,"云端翻译",true);
        choice(p,"DeepSeek",engine>=3?(engine==3?"Flash":"Pro")+" · 今日预估 "+cloud.today():"填写 API Key · 按用量付费",engine>=3&&!demo,v->{
            sheet.dismiss();cloudSettings();
        });
        label(p,"阅读与页面",true);
        CheckBox bigger=new CheckBox(this);bigger.setText("放大简体中文译文");bigger.setTextColor(INK);bigger.setChecked(large);
        bigger.setOnCheckedChangeListener((btn,v)->{large=v;prefs.edit().putBoolean("large",v).apply();reader.update();});
        p.addView(bigger,-1,dp(46));
        choice(p,demo?"进入 Telegram":"离线试译",demo?"在 Telegram 网页登录":"只用示例消息和本机模型",false,v->{sheet.dismiss();open(!demo);});
        choice(p,"重新加载 Telegram "+(usingA?"A":"K"),"网页加载异常时可重试",false,v->{sheet.dismiss();open(false);});
        choice(p,"切换到 Telegram "+(usingA?"K":"A"),"备用网页版，可能需要重新登录",false,v->{
            sheet.dismiss();usingA=!usingA;prefs.edit().putBoolean("a",usingA).apply();open(false);
        });
        label(p,"伴译 1.2.0  ·  独立网页阅读器\n聊天收发需要网络。首次运行请保持足够的存储空间。",false);
        showSheet(p);
    }
    private void cloudSettings(){
        LinearLayout p=stack(false);heading(p,"DeepSeek 与费用");
        label(p,"选择翻译模型",true);
        RadioGroup group=new RadioGroup(this);
        for(int i=3;i<=4;i++){
            RadioButton radio=new RadioButton(this);radio.setId(i);
            radio.setText(i==3?"Flash   日常聊天":"Pro   复杂语境");radio.setTextColor(INK);
            group.addView(radio,-1,dp(43));
        }
        group.check(engine==4?4:3);p.addView(group,-1,-2);
        label(p,"API Key",true);
        EditText key=new EditText(this);
        key.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD);
        key.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        key.setText(apiKey);key.setSingleLine(true);key.setHint("粘贴 DeepSeek 的密钥");key.setSaveEnabled(false);
        key.setImeOptions(EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING|EditorInfo.IME_ACTION_NEXT);
        p.addView(key,-1,-2);
        CheckBox remember=new CheckBox(this);remember.setText("用 Android 密钥库加密保存");remember.setTextColor(INK);
        remember.setChecked(prefs.contains("secret"));p.addView(remember,-1,dp(44));
        label(p,"每天最多预估支出（元）",true);
        EditText limit=new EditText(this);limit.setInputType(InputType.TYPE_CLASS_NUMBER|InputType.TYPE_NUMBER_FLAG_DECIMAL);
        limit.setText(String.format(Locale.US,"%.2f",budget));limit.setSingleLine(true);p.addView(limit,-1,-2);
        label(p,cloud.summary(),false);
        label(p,"按北京时间和接口返回的用量估算。未确认的请求会占用预算，最终以 DeepSeek 账单为准。",false);
        CheckBox agree=new CheckBox(this);agree.setText("我同意将屏幕可见的待译消息发给 DeepSeek，并承担 API 费用。");
        agree.setTextColor(INK);p.addView(agree,-1,-2);
        p.addView(button("启用云端翻译",true,v->{
            String secret=key.getText().toString().trim();
            if(!secret.matches("[!-~]{10,512}")){key.setError("请填写有效的 API Key");return;}
            if(!agree.isChecked()){toast("启用前请确认消息发送与费用");return;}
            String raw=limit.getText().toString().trim().replace(',','.');
            if(!raw.matches("[0-9]{1,7}(\\.[0-9]{1,2})?") || Double.parseDouble(raw)<0.01 || Double.parseDouble(raw)>1000000){
                limit.setError("请输入 0.01 至 1000000，最多两位小数");return;
            }
            try {Vault.save(prefs,remember.isChecked()?secret:"");}
            catch(Exception e){toast("无法加密，请取消勾选保存后重试");return;}
            apiKey=secret;budget=Double.parseDouble(raw);prefs.edit().putString("budget",raw).apply();
            select(group.getCheckedRadioButtonId());sheet.dismiss();
        }),-1,-2);
        label(p,"切回本机后，不再提交新的云端翻译请求。",false);
        if(!apiKey.isEmpty() || prefs.contains("secret")){
            p.addView(button("清除密钥并切回本机",false,v->{
                prefs.edit().remove("secret").apply();apiKey="";select(local);sheet.dismiss();toast("已清除密钥");
            }),-1,-2);
        }
        showSheet(p);sheet.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
    }
}
