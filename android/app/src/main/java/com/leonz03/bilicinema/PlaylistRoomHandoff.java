package com.leonz03.bilicinema;

import java.util.Collections;
import org.json.JSONObject;

/** Seeds a new room from the solo queue while the local player still owns playback. */
final class PlaylistRoomHandoff {
    @FunctionalInterface interface Sender { boolean send(JSONObject command); }
    record Playback(double position, double rate, boolean playing, boolean ready, boolean buffering) { }

    private final RoomPlaylist local;
    private long initialQueueRevision, selectionQueueRevision = -1, selectionSyncRevision;
    private Playback published;

    PlaylistRoomHandoff(RoomPlaylist local) { this.local = local; }

    void begin(JSONObject welcome, Sender sender) throws Exception {
        initialQueueRevision = queueRevision(welcome);
        if (welcome.optJSONObject("media") != null || local.current == null)
            throw new IllegalStateException("房间无法接续当前影片");
        // Select consumes this entry into the room's current row without issuing a start at zero.
        // Filling the waiting queue afterwards leaves all 20 slots available to it.
        requireSent(sender, RoomPlaylist.setCommand(initialQueueRevision,
                Collections.singletonList(local.current), local.autoplay, false));
        requireSent(sender, new JSONObject().put("type", "select").put("media", local.current.media));
    }

    boolean accept(JSONObject snapshot, Playback playback, Sender sender) throws Exception {
        JSONObject selected = snapshot.optJSONObject("media");
        if (!MediaIdentity.key(local.current.media).equals(MediaIdentity.key(selected))) return false;
        long queueRevision = queueRevision(snapshot);
        long syncRevision = snapshot.optLong("syncRevision", -1);
        if (published != null) {
            JSONObject host = snapshot.optJSONObject("host");
            return queueRevision > selectionQueueRevision && syncRevision > selectionSyncRevision
                    && host != null && host.optBoolean("ready") == published.ready()
                    && host.optBoolean("buffering") == published.buffering();
        }

        JSONObject current = snapshot.getJSONObject("playlist").optJSONObject("current");
        if (queueRevision <= initialQueueRevision || current == null
                || !RoomPlaylist.same(local.current.media, current.optJSONObject("media"))) return false;

        selectionQueueRevision = queueRevision;
        selectionSyncRevision = syncRevision;
        published = playback;
        long mediaRevision = snapshot.getLong("mediaRevision");
        requireSent(sender, RoomPlaylist.setCommand(queueRevision, local.items, local.autoplay, false));
        requireSent(sender, new JSONObject().put("type", "sync").put("media", local.current.media)
                .put("positionSeconds", playback.position()).put("rate", playback.rate()).put("playing", playback.playing()));
        requireSent(sender, new JSONObject().put("type", "buffering").put("buffering", playback.buffering())
                .put("mediaRevision", mediaRevision));
        requireSent(sender, new JSONObject().put("type", "ready").put("ready", playback.ready())
                .put("mediaRevision", mediaRevision));
        return false;
    }

    private static long queueRevision(JSONObject state) {
        JSONObject playlist = state == null ? null : state.optJSONObject("playlist");
        long revision = playlist == null ? -1 : playlist.optLong("revision", -1);
        if (revision < 0) throw new IllegalStateException("当前房间服务暂不支持片单");
        return revision;
    }

    private static void requireSent(Sender sender, JSONObject command) {
        if (!sender.send(command)) throw new IllegalStateException("房间连接已断开");
    }
}
