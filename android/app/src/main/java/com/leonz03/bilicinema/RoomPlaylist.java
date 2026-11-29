package com.leonz03.bilicinema;

import org.json.JSONArray;
import org.json.JSONObject;
import java.net.URI;
import java.util.ArrayList;
import java.util.List;

/** Validated room playlist data and the small deterministic queue transitions. */
final class RoomPlaylist {
    static final int MAX_ITEMS = 20;
    final long revision;
    final boolean autoplay, finished;
    final List<Item> items;
    final Item current;

    static final class Item {
        final JSONObject media;
        final String title, cover;
        final double durationSeconds;
        final android.graphics.Bitmap thumbnail;
        Item(JSONObject media, String title, double durationSeconds, String cover) {
            this(media,title,durationSeconds,cover,null);
        }
        private Item(JSONObject media, String title, double durationSeconds, String cover, android.graphics.Bitmap thumbnail) {
            this.media = identity(media); this.title = title; this.durationSeconds = durationSeconds; this.cover = cover; this.thumbnail=thumbnail;
        }
        Item withThumbnail(android.graphics.Bitmap image) { return new Item(media,title,durationSeconds,cover,image); }
        JSONObject json() throws Exception {
            JSONObject out = new JSONObject().put("media", copy(media)).put("title", title);
            if (durationSeconds > 0) out.put("durationSeconds", durationSeconds);
            if (!cover.isEmpty()) out.put("cover", cover);
            return out;
        }
    }

    RoomPlaylist(long revision, boolean autoplay, List<Item> items, Item current, boolean finished) {
        this.revision = revision; this.autoplay = autoplay; this.items = new ArrayList<>(items);
        this.current = current; this.finished = finished;
    }
    RoomPlaylist playAt(int index) {
        if (index < 0 || index >= items.size()) throw new IndexOutOfBoundsException("playlist index");
        List<Item> remaining = new ArrayList<>(items); Item selected = remaining.remove(index);
        return new RoomPlaylist(revision + 1, autoplay, remaining, selected, false);
    }
    RoomPlaylist ended() {
        if (autoplay && !items.isEmpty()) return playAt(0);
        return new RoomPlaylist(revision, autoplay, items, current, items.isEmpty());
    }
    static RoomPlaylist empty() { return new RoomPlaylist(0, true, new ArrayList<>(), null, false); }
    static RoomPlaylist parse(JSONObject value) throws Exception {
        if (value == null) throw new IllegalArgumentException("playlist missing");
        long revision = value.optLong("revision", -1);
        if (revision < 0 || !(value.opt("autoplay") instanceof Boolean)) throw new IllegalArgumentException("playlist revision/autoplay");
        JSONArray raw = value.optJSONArray("items");
        if (raw == null || raw.length() > MAX_ITEMS) throw new IllegalArgumentException("playlist item count");
        List<Item> items = new ArrayList<>();
        for (int i = 0; i < raw.length(); i++) items.add(parseItem(raw.getJSONObject(i)));
        for (int i = 0; i < items.size(); i++) for (int j = 0; j < i; j++)
            if (same(items.get(i).media, items.get(j).media)) throw new IllegalArgumentException("playlist duplicate");
        Item current = value.isNull("current") ? null : parseItem(value.getJSONObject("current"));
        if (!(value.opt("finished") instanceof Boolean)) throw new IllegalArgumentException("playlist finished");
        return new RoomPlaylist(revision, value.getBoolean("autoplay"), items, current, value.getBoolean("finished"));
    }
    static Item parseItem(JSONObject raw) throws Exception {
        if (raw == null) throw new IllegalArgumentException("playlist item");
        JSONObject media = raw.optJSONObject("media");
        if (!validMedia(media)) throw new IllegalArgumentException("playlist media");
        String title = raw.optString("title", "");
        if (title.isEmpty() || title.length() > 80) throw new IllegalArgumentException("playlist title");
        double duration = raw.optDouble("durationSeconds", 0);
        if (!Double.isFinite(duration) || duration < 0 || duration > 86400) throw new IllegalArgumentException("playlist duration");
        String cover = raw.optString("cover", "");
        if (!cover.isEmpty() && !validCover(cover)) throw new IllegalArgumentException("playlist cover");
        return new Item(media, title, duration, cover);
    }
    static boolean validMedia(JSONObject media) {
        if (media == null) return false;
        long ep=media.optLong("episodeId"), aid=media.optLong("aid"), cid=media.optLong("cid");
        String bvid=media.optString("bvid", "");
        return (ep > 0 && media.opt("episodeId") instanceof Number || aid > 0 && media.opt("aid") instanceof Number
                || cid > 0 && media.opt("cid") instanceof Number || bvid.matches("BV[0-9A-Za-z]{10}"));
    }
    static boolean validCover(String value) {
        if (value == null || value.length() > 192 || !value.matches("https://[\\x21-\\x7e]+")) return false;
        try {
            URI uri = URI.create(value); String host = uri.getHost();
            return "https".equals(uri.getScheme()) && host != null && uri.getRawUserInfo() == null
                    && uri.getRawQuery() == null && uri.getRawFragment() == null
                    && (host.equals("hdslb.com") || host.endsWith(".hdslb.com") || host.equals("biliimg.com") || host.endsWith(".biliimg.com"));
        } catch (RuntimeException error) { return false; }
    }
    static String key(JSONObject media) {
        if (media == null) return "";
        long ep = media.optLong("episodeId"); if (ep > 0) return "ep:" + ep;
        long cid = media.optLong("cid"); if (cid > 0) return "cid:" + cid;
        String bv = media.optString("bvid", ""); if (!bv.isEmpty()) return "bvid:" + bv;
        long aid = media.optLong("aid"); return aid > 0 ? "aid:" + aid : "";
    }
    private static JSONObject identity(JSONObject media) {
        if (!validMedia(media)) throw new IllegalArgumentException("playlist media identity");
        JSONObject safe=new JSONObject();
        try {
            if (media.optLong("episodeId")>0) safe.put("episodeId",media.optLong("episodeId"));
            if (media.optLong("aid")>0) safe.put("aid",media.optLong("aid"));
            if (media.optLong("cid")>0) safe.put("cid",media.optLong("cid"));
            String bv=media.optString("bvid",""); if (bv.matches("BV[0-9A-Za-z]{10}")) safe.put("bvid",bv);
            return safe;
        } catch (Exception error) { throw new IllegalArgumentException(error); }
    }
    static boolean same(JSONObject left, JSONObject right) { return !key(left).isEmpty() && key(left).equals(key(right)); }
    static JSONArray toJson(List<Item> items) throws Exception {
        JSONArray out = new JSONArray(); for (Item item : items) out.put(item.json()); return out;
    }
    static JSONObject setCommand(long revision, List<Item> items, boolean autoplay, boolean start) throws Exception {
        JSONObject command = new JSONObject().put("type", "playlistSet").put("revision", revision)
                .put("items", toJson(items)).put("autoplay", autoplay);
        if (start) command.put("start", true);
        return command;
    }
    private static JSONObject copy(JSONObject value) {
        if (value == null) return new JSONObject();
        try { return new JSONObject(value.toString()); } catch (Exception error) { throw new IllegalArgumentException(error); }
    }
}
