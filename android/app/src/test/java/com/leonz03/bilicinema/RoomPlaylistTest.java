package com.leonz03.bilicinema;

import java.util.ArrayList;
import java.util.List;
import org.json.JSONArray;
import org.json.JSONObject;
import org.junit.Test;
import static org.junit.Assert.*;

public class RoomPlaylistTest {
    private RoomPlaylist.Item item(String media, String title) throws Exception {
        return RoomPlaylist.parseItem(new JSONObject().put("media", new JSONObject(media)).put("title", title)
                .put("durationSeconds", 42).put("cover", "https://i0.hdslb.com/bfs/archive/a.jpg"));
    }

    @Test public void parseAndSerializeKeepOnlySafeIdentityAndBoundedMetadata() throws Exception {
        JSONObject raw = new JSONObject().put("media", new JSONObject().put("episodeId", 7).put("aid", 9).put("cookie", "secret"))
                .put("title", "Episode").put("cover", "https://i0.hdslb.com/bfs/archive/a.jpg");
        JSONObject state = new JSONObject().put("revision", 3).put("autoplay", true).put("items", new JSONArray().put(raw))
                .put("current", JSONObject.NULL).put("finished", false);
        RoomPlaylist parsed = RoomPlaylist.parse(state);
        JSONObject serialized = parsed.items.get(0).json();
        assertFalse(serialized.getJSONObject("media").has("cookie"));
        assertEquals("ep:7", RoomPlaylist.key(serialized.getJSONObject("media")));
        assertTrue(parsed.autoplay);
        assertEquals(3, parsed.revision);
    }

    @Test public void autoplayTakesQueueHeadAndNaturalFinalEndMarksFinished() throws Exception {
        RoomPlaylist first = new RoomPlaylist(0, true,
                java.util.Arrays.asList(item("{\"aid\":1}","One"),item("{\"aid\":2}","Two")), null, false);
        RoomPlaylist playing = first.ended();
        assertEquals("aid:1", RoomPlaylist.key(playing.current.media));
        assertEquals(1, playing.items.size());
        assertFalse(playing.finished);
        RoomPlaylist last = playing.ended();
        assertEquals("aid:2", RoomPlaylist.key(last.current.media));
        assertTrue(last.items.isEmpty());
        assertTrue(last.ended().finished);
    }

    @Test public void manualPlayRemovesSelectedEntryWithoutReorderingOthers() throws Exception {
        RoomPlaylist start = new RoomPlaylist(4, false, java.util.Arrays.asList(
                item("{\"aid\":1}","One"), item("{\"aid\":2}","Two"), item("{\"aid\":3}","Three")), null, false);
        RoomPlaylist jumped = start.playAt(1);
        assertEquals("aid:2", RoomPlaylist.key(jumped.current.media));
        assertEquals("aid:1", RoomPlaylist.key(jumped.items.get(0).media));
        assertEquals("aid:3", RoomPlaylist.key(jumped.items.get(1).media));
        assertFalse(jumped.autoplay);
    }

    @Test public void hostingContinuesTheCurrentPartAndWaitsForTheOrderedQueueAndTimeline() throws Exception {
        RoomPlaylist.Item current = item("{\"bvid\":\"BV1xx411c7mD\",\"cid\":302}", "Current part");
        List<RoomPlaylist.Item> pending = new ArrayList<>();
        for (int i = 1; i <= RoomPlaylist.MAX_ITEMS; i++) pending.add(item("{\"aid\":" + i + "}", "Pending " + i));
        PlaylistRoomHandoff handoff = new PlaylistRoomHandoff(new RoomPlaylist(8, false, pending, current, false));
        List<JSONObject> sent = new ArrayList<>();
        PlaylistRoomHandoff.Playback playback = new PlaylistRoomHandoff.Playback(75.5, 1.5, false, true, false);

        handoff.begin(roomState(0, 0, null, false), sent::add);
        assertEquals("playlistSet", sent.get(0).getString("type"));
        assertFalse(sent.get(0).has("start"));
        assertEquals("Current part", sent.get(0).getJSONArray("items").getJSONObject(0).getString("title"));
        assertEquals("select", sent.get(1).getString("type"));
        assertEquals(302, sent.get(1).getJSONObject("media").getLong("cid"));
        JSONObject wrongPart = roomState(2, 0, item("{\"bvid\":\"BV1xx411c7mD\",\"cid\":301}", "Earlier part"), false);
        assertFalse(handoff.accept(wrongPart, playback, sent::add));
        assertEquals(2, sent.size());

        assertFalse(handoff.accept(roomState(2, 0, current, false), playback, sent::add));
        JSONObject queue = sent.get(2), timeline = sent.get(3);
        assertEquals(2, queue.getLong("revision"));
        assertFalse(queue.getBoolean("autoplay"));
        assertFalse(queue.has("start"));
        JSONArray queued = queue.getJSONArray("items");
        assertEquals(RoomPlaylist.MAX_ITEMS, queued.length());
        for (int i = 0; i < queued.length(); i++)
            assertEquals(i + 1, queued.getJSONObject(i).getJSONObject("media").getLong("aid"));
        assertEquals("sync", timeline.getString("type"));
        assertEquals(75.5, timeline.getDouble("positionSeconds"), 0);
        assertEquals(1.5, timeline.getDouble("rate"), 0);
        assertFalse(timeline.getBoolean("playing"));
        assertTrue(sent.get(5).getBoolean("ready"));
        assertFalse(handoff.accept(roomState(3, 1, current, false), playback, sent::add));
        assertTrue(handoff.accept(roomState(3, 1, current, true), playback, sent::add));
        assertEquals(6, sent.size());
    }

    private static JSONObject roomState(long queueRevision, long syncRevision, RoomPlaylist.Item current, boolean ready) throws Exception {
        return new JSONObject().put("syncRevision", syncRevision).put("mediaRevision", current == null ? 0 : 1)
            .put("media", current == null ? JSONObject.NULL : current.media)
            .put("playlist", new JSONObject().put("revision", queueRevision).put("current", current == null ? JSONObject.NULL : current.json()))
            .put("host", new JSONObject().put("ready", ready).put("buffering", false));
    }

    @Test public void rejectDuplicateKeysAndUnsafeCovers() throws Exception {
        RoomPlaylist.Item a = item("{\"episodeId\":1,\"cid\":8}","One");
        RoomPlaylist.Item b = item("{\"episodeId\":1,\"cid\":9}","Duplicate episode");
        assertTrue(RoomPlaylist.same(a.media,b.media));
        assertFalse(RoomPlaylist.validCover("https://evil.hdslb.com.example/a"));
        assertFalse(RoomPlaylist.validCover("https://i0.hdslb.com/a?token=x"));
        assertFalse(RoomPlaylist.validCover("https://user@i0.hdslb.com/a"));
        assertTrue(RoomPlaylist.validCover("https://i0.biliimg.com/a.jpg"));
    }

    @Test public void rejectOverlongQueueAndTitles() throws Exception {
        JSONArray rows = new JSONArray(); JSONObject one = new JSONObject().put("media",new JSONObject().put("aid",1)).put("title","One");
        for(int i=0;i<=RoomPlaylist.MAX_ITEMS;i++) rows.put(new JSONObject(one.toString()).put("media",new JSONObject().put("aid",i+1)));
        try { RoomPlaylist.parse(new JSONObject().put("revision",0).put("autoplay",true).put("items",rows).put("current",JSONObject.NULL).put("finished",false)); fail("Expected queue bound"); }
        catch (IllegalArgumentException expected) { }
        try { item("{\"aid\":1}",new String(new char[81]).replace('\0','x')); fail("Expected title bound"); }
        catch (IllegalArgumentException expected) { }
    }
}
