package cn.shengdu.audio;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.media.projection.*;
import android.net.Uri;
import android.os.*;
import android.provider.Settings;

/** Both the main screen and the Quick Settings tile require a new, user-approved projection. */
abstract class CaptureActivity extends Activity {
    private static final int MIC=17, PROJECT=18;
    boolean asking;
    @Override protected void onCreate(Bundle saved){
        super.onCreate(saved);
        asking=saved!=null && saved.getBoolean("asking",false);
    }
    @Override public void onSaveInstanceState(Bundle out){
        out.putBoolean("asking",asking);super.onSaveInstanceState(out);
    }
    void completed(boolean ok){}
    private void cancelled(String text){
        StreamService.message=text;asking=false;completed(false);
    }
    final void beginCapture(){
        if(asking || StreamService.status!=StreamService.IDLE)return;
        StreamService.message="";asking=true;
        if(checkSelfPermission(Manifest.permission.RECORD_AUDIO)!=PackageManager.PERMISSION_GRANTED){
            if(getSharedPreferences("ui",0).getBoolean("denied",false) && !shouldShowRequestPermissionRationale(Manifest.permission.RECORD_AUDIO)){
                asking=false;
                new AlertDialog.Builder(this).setTitle("需要录音权限")
                    .setMessage("Android 要求授予录音权限后才能读取应用声音。请在权限设置中允许使用麦克风，声渡不会采集麦克风输入。")
                    .setNegativeButton("取消",null).setPositiveButton("去设置",(d,w)->{
                        try{startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,Uri.parse("package:"+getPackageName())));}
                        catch(RuntimeException ignored){}
                    }).setOnDismissListener(d->completed(false)).show();
            }else requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO},MIC);
        }else project();
    }
    private void project(){
        try{
            MediaProjectionManager m=getSystemService(MediaProjectionManager.class);
            Intent ask=Build.VERSION.SDK_INT>=34?m.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay()):m.createScreenCaptureIntent();
            startActivityForResult(ask,PROJECT);
        }catch(RuntimeException ex){cancelled("系统未能打开共享授权，请稍后重试");}
    }
    @Override public void onRequestPermissionsResult(int req,String[] perms,int[] grants){
        super.onRequestPermissionsResult(req,perms,grants);
        if(req!=MIC)return;
        if(grants.length>0 && grants[0]==PackageManager.PERMISSION_GRANTED){project();return;}
        getSharedPreferences("ui",0).edit().putBoolean("denied",true).apply();
        cancelled("未授权录音，没有开始采集。重新点「开始串流」即可重试。");
    }
    @Override protected void onActivityResult(int req,int result,Intent data){
        super.onActivityResult(req,result,data);
        if(req!=PROJECT)return;
        if(result!=RESULT_OK||data==null){cancelled("已取消共享，声音没有传出");return;}
        asking=false;
        if(StreamService.status!=StreamService.IDLE){completed(false);return;}
        try{
            startForegroundService(new Intent(this,StreamService.class).putExtra("data",data));
        }catch(RuntimeException ex){cancelled("无法启动串流，请在前台重新开始");return;}
        completed(true);
    }
}
