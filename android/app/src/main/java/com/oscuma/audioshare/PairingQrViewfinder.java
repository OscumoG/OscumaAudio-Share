package com.oscuma.audioshare;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Rect;
import android.util.AttributeSet;
import com.journeyapps.barcodescanner.ViewfinderView;

/** Square corner guides replace the library's one-dimensional barcode laser. */
public final class PairingQrViewfinder extends ViewfinderView {
    private final Paint corners = new Paint(Paint.ANTI_ALIAS_FLAG);

    public PairingQrViewfinder(Context context, AttributeSet attrs) {
        super(context, attrs);
        setLaserVisibility(false);
        corners.setColor(0xFFD3B8FF);
        corners.setStyle(Paint.Style.STROKE);
        corners.setStrokeWidth(3 * getResources().getDisplayMetrics().density);
        corners.setStrokeCap(Paint.Cap.ROUND);
    }

    @Override public void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        Rect frame = framingRect;
        if (frame == null) return;
        float length = Math.min(frame.width(), frame.height()) * 0.09f;
        float inset = corners.getStrokeWidth() / 2;
        float left = frame.left + inset, right = frame.right - inset;
        float top = frame.top + inset, bottom = frame.bottom - inset;
        canvas.drawLine(left, top, left + length, top, corners);
        canvas.drawLine(left, top, left, top + length, corners);
        canvas.drawLine(right - length, top, right, top, corners);
        canvas.drawLine(right, top, right, top + length, corners);
        canvas.drawLine(left, bottom - length, left, bottom, corners);
        canvas.drawLine(left, bottom, left + length, bottom, corners);
        canvas.drawLine(right, bottom - length, right, bottom, corners);
        canvas.drawLine(right - length, bottom, right, bottom, corners);
    }
}
