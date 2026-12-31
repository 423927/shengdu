package cn.shengdu.audio;
import android.animation.ValueAnimator;
import android.content.Context;
import android.graphics.*;
import android.graphics.drawable.Drawable;
import android.view.View;
import java.util.Arrays;

final class DevicesView extends View {
    final Drawable picture;
    final Paint p=new Paint(Paint.ANTI_ALIAS_FLAG|Paint.FILTER_BITMAP_FLAG);
    final float[] wave={.17f,.33f,.59f,.28f,.83f,.48f,.25f,.4f,.13f};
    final float[] levels=wave.clone();
    float phase=0;int state=StreamService.IDLE;
    boolean motion;
    DevicesView(Context c){
        super(c);picture=c.getDrawable(R.drawable.devices);
        picture.setBounds(0,0,1080,828);
        p.setStrokeCap(Paint.Cap.ROUND);
        motion=ValueAnimator.areAnimatorsEnabled();
        setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
    }
    void update(int s,int peak){
        boolean active=s==Link.UDP||s==Link.TCP;
        boolean redraw=state!=s;
        if(motion && (s==0 || s==StreamService.STARTING || active && peak>10)){
            phase+=.46f;redraw=true;
        }
        state=s;
        for(int j=0;j<wave.length;j++){
            float target=wave[j];
            if(active && motion){
                float energy=(float)Math.min(1,Math.sqrt(peak/14000.0));
                float a=(float)Math.abs(Math.sin(phase*1.51+j*1.88)*.56+Math.cos(phase*.68-j*.82)*.44);
                target=.06f+Math.min(1,energy*1.3f)*(.4f*target+.8f*a);
            }else if((state==0||state==StreamService.STARTING)&&motion){
                target=.12f+.52f*(float)Math.pow(Math.max(0,Math.cos(j*.57-phase*.45)),2);
            }
            if(Math.abs(levels[j]-target)>.005f){
                levels[j]+= .45f*(target-levels[j]);redraw=true;
            }
        }
        if(redraw)invalidate();
    }
    @Override protected void onDraw(Canvas c){
        super.onDraw(c);
        float scale=Math.min(getWidth()/360f,getHeight()/276f);
        c.save(); c.translate((getWidth()-360*scale)/2,(getHeight()-276*scale)/2);c.scale(scale,scale);
        c.save();c.scale(1f/3,1f/3);picture.draw(c);c.restore();
        p.setColor(0xfffcffff);p.setStrokeWidth(5.2f);
        if(state==Link.PAUSE) {
            p.setStrokeWidth(8);c.drawLine(187,110,187,137,p);c.drawLine(203,110,203,137,p);
        }else for(int j=0;j<9;j++){
            float x=195+(j-4)*9.3f,y=122,height=2+levels[j]*26;
            c.drawLine(x,y-height,x,y+height,p);
        }
        c.restore();
    }
}
