package com.oscuma.audioshare;
import java.io.*;
import java.util.HexFormat;
public class ProtocolSmoke {
    public static void main(String[] args) throws Exception {
        ByteArrayOutputStream bytes=new ByteArrayOutputStream();
        DataOutputStream out=new DataOutputStream(bytes);
        Protocol.write(out,Protocol.FLAGS,new byte[]{3});
        Protocol.write(out,Protocol.MIC,new byte[]{0x12,0x34});
        if(!HexFormat.of().formatHex(bytes.toByteArray()).equals("03000000010301000000021234"))
            throw new AssertionError("Incorrect wire bytes");
        DataInputStream in=new DataInputStream(new ByteArrayInputStream(bytes.toByteArray()));
        Protocol.Frame a=Protocol.read(in),b=Protocol.read(in);
        if(a.kind!=3||a.payload[0]!=3||b.kind!=1||b.payload[1]!=0x34)throw new AssertionError("Incorrect decode");
        try{
            Protocol.read(new DataInputStream(new ByteArrayInputStream(new byte[]{2,0x7f,-1,-1,-1})));
            throw new AssertionError("Oversized payload accepted");
        }catch(IOException expected){}
        System.out.println("Protocol smoke tests passed.");
    }
}
