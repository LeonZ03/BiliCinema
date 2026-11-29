package com.leonz03.bilicinema;

import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.os.Handler;
import android.os.SystemClock;
import android.util.LruCache;
import android.widget.ImageView;
import java.lang.ref.WeakReference;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** Public artwork uses a separate resolver so that a slow thumbnail never blocks playback. */
final class PlaylistCoverLoader {
    private final Handler main;
    private final BilibiliMediaResolver resolver = new BilibiliMediaResolver();
    private final ExecutorService work = Executors.newSingleThreadExecutor();
    private final LruCache<String, Bitmap> cache = new LruCache<>(24);
    private final LruCache<String, Long> retryAfter = new LruCache<>(24);
    private final Map<String, List<WeakReference<ImageView>>> waiting = new HashMap<>();
    private boolean closed;

    PlaylistCoverLoader(Handler main) { this.main = main; }

    void bind(ImageView view, RoomPlaylist.Item item) {
        if (item.thumbnail != null) {
            view.setImageBitmap(item.thumbnail);
            if (!item.cover.isEmpty()) cache.put(item.cover, item.thumbnail);
            return;
        }
        String cover = item.cover;
        if (closed || !RoomPlaylist.validCover(cover)) return;
        Bitmap existing = cache.get(cover);
        if (existing != null) { view.setImageBitmap(existing); return; }
        Long retryTime = retryAfter.get(cover);
        if (retryTime != null && retryTime > SystemClock.elapsedRealtime()) return;
        List<WeakReference<ImageView>> views = waiting.get(cover);
        if (views != null) { views.add(new WeakReference<>(view)); return; }

        views = new ArrayList<>();
        views.add(new WeakReference<>(view));
        waiting.put(cover, views);
        work.execute(() -> {
            Bitmap artwork = load(cover);
            main.post(() -> complete(cover, artwork));
        });
    }

    private Bitmap load(String cover) {
        try { return decode(resolver.cover(cover)); }
        catch (Exception error) { return null; }
    }

    private void complete(String cover, Bitmap artwork) {
        List<WeakReference<ImageView>> views = waiting.remove(cover);
        if (closed || views == null) return;
        if (artwork == null) {
            retryAfter.put(cover, SystemClock.elapsedRealtime() + 30_000);
            return;
        }
        cache.put(cover, artwork);
        for (WeakReference<ImageView> reference : views) {
            ImageView view = reference.get();
            if (view != null) view.setImageBitmap(artwork);
        }
    }

    static Bitmap decode(byte[] bytes) {
        BitmapFactory.Options bounds = new BitmapFactory.Options();
        bounds.inJustDecodeBounds = true;
        BitmapFactory.decodeByteArray(bytes, 0, bytes.length, bounds);
        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null;
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inSampleSize = 1;
        while (bounds.outWidth / options.inSampleSize > 320 || bounds.outHeight / options.inSampleSize > 320) {
            options.inSampleSize *= 2;
        }
        return BitmapFactory.decodeByteArray(bytes, 0, bytes.length, options);
    }

    void close() {
        closed = true;
        waiting.clear();
        cache.evictAll();
        retryAfter.evictAll();
        work.shutdownNow();
        resolver.close();
    }
}
