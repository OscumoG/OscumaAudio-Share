package com.oscuma.audioshare;

import android.Manifest;
import android.app.Activity;
import android.content.pm.PackageManager;
import android.os.Bundle;
import android.text.InputType;
import android.widget.*;

public final class MainActivity extends Activity implements Session.Events {
    private EditText host,port,code;
    private Button connect;
    private Switch mic,receive;
    private TextView status;
    private Session session;
    private boolean ready=false,updating=false;

    @Override public void onCreate(Bundle state){
        super.onCreate(state);
        LinearLayout root=new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        int p=(int)(20*getResources().getDisplayMetrics().density);
        root.setPadding(p,p,p,p);
        ScrollView scroll=new ScrollView(this);scroll.addView(root);
        TextView title=new TextView(this);title.setText("OscumaAudio Share");title.setTextSize(25);root.addView(title);
        label(root,"Dirección IP del PC");
        host=new EditText(this);host.setSingleLine(true);host.setHint("192.168.1.100");
        host.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);root.addView(host);
        label(root,"Puerto TCP");
        port=new EditText(this);port.setSingleLine(true);port.setInputType(InputType.TYPE_CLASS_NUMBER);
        port.setText(String.valueOf(Protocol.DEFAULT_PORT));root.addView(port);
        label(root,"Código de emparejamiento");
        code=new EditText(this);code.setSingleLine(true);code.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD);root.addView(code);
        connect=new Button(this);connect.setText("Conectar");root.addView(connect);
        mic=new Switch(this);mic.setText("Compartir mi micrófono");root.addView(mic);
        receive=new Switch(this);receive.setText("Recibir audio del PC");root.addView(receive);
        status=label(root,"Desconectado");
        label(root,"Activa cada dirección en ambos dispositivos. El micrófono se apaga al salir de la aplicación.");
        label(root,"Usa auriculares si activas ambas direcciones para evitar eco.");
        mic.setEnabled(false);receive.setEnabled(false);
        mic.setOnCheckedChangeListener((button,checked)->{
            if(updating)return;
            if(checked&&checkSelfPermission(Manifest.permission.RECORD_AUDIO)!=PackageManager.PERMISSION_GRANTED){
                updating=true;mic.setChecked(false);updating=false;
                requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO},20);
            }
            applyFlags();
        });
        receive.setOnCheckedChangeListener((button,checked)->{if(!updating)applyFlags();});
        connect.setOnClickListener(v->{if(session!=null)disconnect();else begin();});
        setContentView(scroll);
    }
    private TextView label(LinearLayout root,String text){
        TextView view=new TextView(this);view.setText(text);view.setPadding(0,12,0,4);root.addView(view);return view;
    }
    private void begin(){
        try{
            String address=host.getText().toString().trim();
            int number=Integer.parseInt(port.getText().toString().trim());
            if(address.isEmpty()||number<1024||number>65535)throw new IllegalArgumentException("IP o puerto inválido");
            Session next=new Session(address,number,code.getText().toString(),this);
            session=next;ready=false;
            host.setEnabled(false);port.setEnabled(false);code.setEnabled(false);
            connect.setText("Cancelar");status.setText("Conectando y verificando identidad…");
            next.start();
        }catch(Exception e){status.setText(e.getMessage());}
    }
    private void applyFlags(){
        Session active=session;
        if(active!=null&&ready)active.setFlags((mic.isChecked()?1:0)|(receive.isChecked()?2:0));
    }
    private void reset(String message){
        ready=false;updating=true;
        mic.setChecked(false);receive.setChecked(false);updating=false;
        mic.setEnabled(false);receive.setEnabled(false);
        host.setEnabled(true);port.setEnabled(true);code.setEnabled(true);
        connect.setText("Conectar");status.setText(message);
    }
    private void disconnect(){
        Session old=session;session=null;
        if(old!=null)old.stop();
        reset("Desconectado");
    }
    @Override public void connected(Session source){runOnUiThread(()->{
        if(session!=source)return;
        ready=true;mic.setEnabled(true);receive.setEnabled(true);
        connect.setText("Desconectar");status.setText("Conectado · activa las direcciones deseadas");
        applyFlags();
    });}
    @Override public void state(Session source,int flags){runOnUiThread(()->{
        if(session!=source||!ready)return;
        status.setText("Conectado · Micrófono: "+((flags&1)!=0?"activo":"inactivo")+
            " · Audio PC: "+((flags&2)!=0?"activo":"inactivo"));
    });}
    @Override public void ended(Session source,String message){runOnUiThread(()->{
        if(session!=source)return;
        session=null;reset(message);
    });}
    @Override public void onRequestPermissionsResult(int request,String[] permissions,int[] results){
        super.onRequestPermissionsResult(request,permissions,results);
        if(request==20&&ready&&results.length>0&&results[0]==PackageManager.PERMISSION_GRANTED)mic.setChecked(true);
    }
    @Override protected void onStop(){disconnect();super.onStop();}
}
