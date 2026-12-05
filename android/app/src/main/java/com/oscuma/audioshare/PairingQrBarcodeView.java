package com.oscuma.audioshare;

import android.content.Context;
import android.graphics.Rect;
import android.util.AttributeSet;
import com.journeyapps.barcodescanner.BarcodeView;

/** The visible guide and the decoder use this same square, including in multi-window. */
public final class PairingQrBarcodeView extends BarcodeView {
    public PairingQrBarcodeView(Context context, AttributeSet attrs) { super(context, attrs); }

    @Override protected Rect calculateFramingRect(Rect container, Rect surface) {
        Rect visible = new Rect(container);
        if (!visible.intersect(surface)) return new Rect();
        int shortest = Math.min(visible.width(), visible.height());
        int side = shortest - 2 * (shortest / 20); // 90% of the available shorter dimension.
        int left = visible.left + (visible.width() - side) / 2;
        int top = visible.top + (visible.height() - side) / 2;
        return new Rect(left, top, left + side, top + side);
    }
}
