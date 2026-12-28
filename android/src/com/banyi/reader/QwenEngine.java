package com.banyi.reader;

import android.content.Context;
import android.net.Uri;
import java.io.*;
import java.security.MessageDigest;
import java.util.Locale;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.zip.ZipFile;

// Model work is serialized. cancel() may also run on the UI thread.
final class QwenEngine {
    static final String[] NAMES={"Qwen3 1.7B", "Qwen3 4B", "Qwen3 0.6B"};
    static final String[] FILES={"Qwen3-1.7B-Q4_K_M.gguf","Qwen3-4B-Instruct-2507-Q4_K_M.gguf","Qwen3-0.6B-Q4_K_M.gguf"};
    static final long[] SIZES={1107409472L,2497281120L,396705472L};
    static final String[] HASHES={
        "b139949c5bd74937ad8ed8c8cf3d9ffb1e99c866c823204dc42c0d91fa181897",
        "3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597",
        "ac2d97712095a558e31573f62f466a3f9d93990898b0ec79d7c974c1780d524a"};
    private static native long openModel(String modelPath,int threads);
    private static native String translate(long handle,String text,int variant);
    private static native void cancel(long handle);
    private static native void closeModel(long handle);
    private final Context app;
    private long handle;
    private int current=-1;
    private final Object lock=new Object();
    QwenEngine(Context context) { app=context.getApplicationContext(); }
    private File file(int n){return new File(app.getNoBackupFilesDir(),FILES[n]);}
    boolean ready(int n){return file(n).length()==SIZES[n];}
    boolean bundled(int n){
        try(android.content.res.AssetFileDescriptor fd=app.getAssets().openFd(FILES[n])) {
            return fd.getLength()==SIZES[n];
        } catch(IOException e){return false;}
    }
    interface Progress { void report(int percent); }
    void install(int n,Uri external,Progress ui) throws Exception {
        File dest=file(n),tmp=new File(dest.getParentFile(),FILES[n]+".part");
        try {
            if(dest.getParentFile().getUsableSpace()+tmp.length()<SIZES[n]+100_000_000L)
                throw new IOException("空间不足，请先清理手机存储");
            MessageDigest digest=MessageDigest.getInstance("SHA-256");
            // Read directly from the APK in bounded buffers. AssetManager can
            // otherwise retain a large mapping during the first model load.
            try(ZipFile apk=external==null?new ZipFile(app.getApplicationInfo().sourceDir):null;
                InputStream in=apk!=null ? apk.getInputStream(apk.getEntry("assets/"+FILES[n])) :
                       app.getContentResolver().openInputStream(external);
                FileOutputStream out=new FileOutputStream(tmp)) {
                if(in==null)throw new IOException();
                byte[] buf=new byte[512*1024]; long size=0; int last=-1;
                for(int len;(len=in.read(buf))!=-1;) {
                    size+=len;
                    if(size>SIZES[n])throw new IOException("文件大小不符");
                    digest.update(buf,0,len);out.write(buf,0,len);
                    int pct=(int)(size*100/SIZES[n]);
                    if(pct!=last){ui.report(pct);last=pct;}
                }
                out.getFD().sync();
            }
            StringBuilder hex=new StringBuilder();
            for(byte b:digest.digest())hex.append(String.format(Locale.US,"%02x",b&255));
            if(tmp.length()!=SIZES[n]||!hex.toString().equals(HASHES[n]))throw new IOException("模型校验失败");
            if(!tmp.renameTo(dest))throw new IOException("无法保存模型");
        } finally {tmp.delete();}
    }
    void close(){
        synchronized(lock){
            if(handle!=0)closeModel(handle);
            handle=0;current=-1;
        }
    }
    void interrupt(){
        synchronized(lock){if(handle!=0)cancel(handle);}
    }
    String run(int variant,String text,AtomicBoolean stop) throws IOException {
        if(!ready(variant))throw new IOException("请先在模型设置里导入 Qwen");
        if(current!=variant||handle==0) {
            close();
            System.loadLibrary("banyi");
            int threads=Math.max(1,Math.min(4,Runtime.getRuntime().availableProcessors()));
            long h=openModel(file(variant).getAbsolutePath(),threads);
            synchronized(lock){handle=h;current=variant;}
            if(h==0)throw new IOException("模型载入失败，可换更小的模型");
        }
        StringBuilder result=new StringBuilder();
        for(int start=0;start<text.length();) {
            if(stop.get())return "";
            int end=boundary(text,start);
            String part=text.substring(start,end).trim();
            if(!part.isEmpty()){
                String value=translate(handle,part,variant);
                if(value==null||value.trim().isEmpty())throw new IOException("本机翻译未完成");
                if(result.length()>0)result.append('\n');
                result.append(value.trim());
            }
            start=end;
        }
        return result.toString();
    }
    // Keep UTF-8 fragments within the native context while favoring sentence breaks.
    static int boundary(String text,int start){
        int i=start,bytes=0,sentence=-1,space=-1;
        while(i<text.length()){
            int cp=text.codePointAt(i);
            bytes+=cp<128?1:cp<2048?2:cp<65536?3:4;
            if(bytes>700)break;
            i+=Character.charCount(cp);
            if(bytes>280 && ".!?。！？\n".indexOf(cp)>=0)sentence=i;
            if(Character.isWhitespace(cp))space=i;
        }
        if(i==text.length())return i;
        return sentence>start?sentence:space>start?space:i;
    }
}
