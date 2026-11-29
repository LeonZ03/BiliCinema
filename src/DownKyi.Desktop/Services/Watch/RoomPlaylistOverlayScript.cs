using System.Text.Json;
using DownKyi.ViewModels;

namespace DownKyi.Services.Watch;

internal static class RoomPlaylistOverlayScript
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static string Build(WatchPlaylistOverlayState state) =>
        Script.Replace("__PLAYLIST_STATE__", JsonSerializer.Serialize(state, JsonOptions), System.StringComparison.Ordinal);

    private const string Script = """
        (() => {
            const state = __PLAYLIST_STATE__;
            const root = window.__biliCinemaPlayerRoot;
            if (!root?.isConnected) return false;
            const element = (tag, cls, text) => {
                const node = document.createElement(tag);
                if (cls) node.className = cls;
                if (text) node.textContent = text;
                return node;
            };
            const button = (label, action, cls, enabled = true) => {
                const node = element('button', cls, label);
                node.type = 'button';
                node.disabled = !enabled;
                node.onclick = action;
                return node;
            };
            const send = (type, fields = {}) => {
                if (typeof invokeCSharpAction === 'function')
                    invokeCSharpAction(JSON.stringify({source:'biliCinemaPlaylist',type,...fields}));
            };
            let ui = window.__biliCinemaPlaylistUi;
            if (!ui) {
                const host = element('div');
                host.id = 'bc-playlist-overlay';
                const css = element('style');
                css.textContent = `
                    #bc-playlist-overlay {position:absolute;inset:0;z-index:2147483646;pointer-events:none;
                        font:14px "Microsoft YaHei UI","Segoe UI",sans-serif;color:#f1f1f1;text-align:left;}
                    #bc-playlist-overlay [hidden] {display:none!important}
                    #bc-playlist-overlay button {border:0;border-radius:7px;background:transparent;color:inherit;
                        font:inherit;min-height:34px;padding:5px 9px;cursor:pointer;pointer-events:auto;}
                    #bc-playlist-overlay button:hover {background:#292c32}
                    #bc-playlist-overlay button:disabled {opacity:.5;cursor:default}
                    #bc-playlist-overlay button:focus-visible, #bc-playlist-overlay input:focus-visible,
                    #bc-playlist-overlay select:focus-visible {outline:2px solid #3ea6ff;outline-offset:-2px}
                    #bc-playlist-overlay #bc-playlist-launch {position:absolute;right:74px;top:16px;
                        background:#131921da;padding:6px 10px;display:flex;align-items:center;gap:7px;min-height:38px;}
                    #bc-playlist-overlay #bc-playlist-launch svg {width:20px;height:20px}
                    #bc-playlist-overlay .bc-list-scrim {position:absolute;inset:0;pointer-events:auto}
                    #bc-playlist-overlay .bc-list-panel {position:absolute;inset:8px 8px 8px auto;
                        width:min(310px, calc(100% - 16px));border:1px solid #373737;border-radius:9px;
                        display:flex;flex-direction:column;padding:12px;gap:9px;box-sizing:border-box;
                        background:rgba(16,18,22,.94);pointer-events:auto;color-scheme:dark}
                    #bc-playlist-overlay .bc-list-line {display:flex;align-items:center;gap:6px}
                    #bc-playlist-overlay .bc-list-between {justify-content:space-between}
                    #bc-playlist-overlay .bc-list-title {font-size:17px;font-weight:650}
                    #bc-playlist-overlay .bc-list-label {font-size:12px;color:#b9b9b9}
                    #bc-playlist-overlay .bc-list-main {background:#3ea6ff;color:#061d2e;font-weight:650}
                    #bc-playlist-overlay .bc-list-main:hover {background:#68b9ff}
                    #bc-playlist-overlay .bc-list-scroll {overflow:auto;flex:1;scrollbar-width:thin;min-height:0}
                    #bc-playlist-overlay .bc-list-row {display:flex;gap:8px;align-items:center;min-height:47px;
                        padding:5px;box-sizing:border-box;border-bottom:1px solid #333}
                    #bc-playlist-overlay .bc-list-current {background:#172b3d;border:1px solid #284966;border-radius:7px;margin:5px 0 12px}
                    #bc-playlist-overlay .bc-list-image {width:60px;height:34px;flex:none;background:#272b33;
                        object-fit:cover;border-radius:4px}
                    #bc-playlist-overlay .bc-list-text {flex:1;overflow:hidden;min-width:0}
                    #bc-playlist-overlay .bc-list-ellipsis {overflow:hidden;white-space:nowrap;text-overflow:ellipsis}
                    #bc-playlist-overlay .bc-list-menu {flex-wrap:wrap;margin:0 0 7px;background:#22262f;border-radius:6px}
                    #bc-playlist-overlay .bc-list-form {display:grid;gap:7px;margin-bottom:10px}
                    #bc-playlist-overlay .bc-list-form input, #bc-playlist-overlay .bc-list-form select {
                        box-sizing:border-box;width:100%;min-width:0;color:inherit;background:#222;border:1px solid #494949;
                        border-radius:6px;padding:6px 8px;min-height:34px;font:inherit;}
                    #bc-playlist-overlay .bc-list-footer button {width:100%}
                `;
                const open = button('片单', () => setOpen(true));
                open.id = 'bc-playlist-launch';
                open.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 6h18M3 11h10M3 16h8m4-3 6 4-6 4z" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg><span>片单</span>';
                open.setAttribute('aria-label','打开片单');
                const scrim = element('div', 'bc-list-scrim');
                const panel = element('section', 'bc-list-panel');
                panel.setAttribute('aria-label','片单');
                const header = element('div', 'bc-list-line bc-list-between');
                const close = button('×', () => setOpen(false, true));
                close.setAttribute('aria-label','关闭片单');
                header.append(element('span','bc-list-title','片单'), close);
                const auto = element('div', 'bc-list-line bc-list-between');
                const body = element('div', 'bc-list-scroll');
                const footer = element('div', 'bc-list-footer');
                panel.append(header,auto,body,footer);
                host.append(css,open,scrim,panel);
                const setOpen = (value, focus = true) => {
                    if (value) window.__biliCinemaChatUi?.closePanel();
                    panel.hidden = scrim.hidden = !value;
                    open.hidden = value;
                    open.setAttribute('aria-expanded', String(value));
                    if (focus) (value ? close : open).focus({preventScroll:true});
                };
                setOpen(false, false);
                scrim.onpointerdown = event => event.preventDefault();
                scrim.onclick = () => setOpen(false, true);
                for (const type of ['click','dblclick','pointerdown','pointerup','pointermove','keydown','keyup','wheel'])
                    host.addEventListener(type,event=>event.stopPropagation());
                window.addEventListener('keydown',event=>{
                    if (event.key !== 'Escape' || panel.hidden || host.hidden) return;
                    event.preventDefault();
                    event.stopImmediatePropagation();
                    setOpen(false, true);
                },true);
                ui = { host, auto, body, footer, panel, input:null, modelInput:null, revision:-1,
                    isOpen:()=>!host.hidden && !panel.hidden, close:()=>setOpen(false,false),
                    hide:()=>{setOpen(false,false);host.hidden=true;} };
                window.__biliCinemaPlaylistUi = ui;
            }
            const full = document.fullscreenElement;
            const mount = full && root.contains(full) && full.tagName !== 'VIDEO' ? full : root;
            if (ui.host.parentElement !== mount) mount.append(ui.host);
            ui.host.hidden = false;
            if (ui.revision === state.revision) return true;
            ui.revision = state.revision;
            const duration = seconds => seconds > 0
                ? Math.floor(seconds/60) + ':' + String(Math.floor(seconds%60)).padStart(2,'0') : '';
            const label = text => element('div','bc-list-label',text);
            const addRow = (entry, detail, current) => {
                const row = element('div','bc-list-row' + (current ? ' bc-list-current' : ''));
                const cover = element(entry.cover ? 'img' : 'div','bc-list-image');
                if (entry.cover) { cover.src = entry.cover; cover.alt = ''; }
                const text = element('div','bc-list-text');
                const title = element('div','bc-list-ellipsis',entry.title);
                title.title = entry.title;
                text.append(title,label([detail,duration(entry.durationSeconds)].filter(Boolean).join(' · ')));
                row.append(cover,text);
                return row;
            };
            const scroll = ui.body.scrollTop;
            const draft = ui.input && state.input === ui.modelInput ? ui.input.value : state.input;
            const keepFocus = document.activeElement === ui.input;
            ui.input = null;
            ui.modelInput = state.input;
            ui.body.replaceChildren();
            ui.auto.replaceChildren(label(state.canEdit ? '自动连播' : state.roleHint));
            const toggle = button(state.autoplay ? '已开启' : '已关闭',()=>send('autoplay'),null,state.writable);
            toggle.setAttribute('role','switch');
            toggle.setAttribute('aria-label','自动连播');
            toggle.setAttribute('aria-checked',String(state.autoplay));
            ui.auto.append(toggle);
            if (state.adding && state.canEdit) {
                const form = element('div','bc-list-form');
                const input = element('input');
                ui.input = input;
                input.maxLength = 4096;
                input.placeholder = 'Ctrl+V 粘贴链接或 BV 号';
                input.value = draft;
                input.setAttribute('aria-label','视频链接');
                const parse = () => send('parse',{input:input.value});
                input.onkeydown = event=>{
                    if (event.key === 'Enter' && !event.isComposing) { event.preventDefault(); parse(); }
                };
                const field = element('div','bc-list-line');
                field.append(input,button('清空',()=>{
                    input.value = '';
                    send('clear');
                    input.focus();
                }));
                form.append(field);
                if (state.choices.length > 1) {
                    const select = element('select');
                    select.setAttribute('aria-label','选择剧集或分 P');
                    select.append(element('option',null,'选择剧集或分 P'));
                    for (const item of state.choices) select.append(element('option',null,item.title));
                    select.selectedIndex = state.selectedIndex + 1;
                    select.onchange = () => send('choose',{index:select.selectedIndex - 1});
                    form.append(select);
                }
                const preview = state.choices[state.selectedIndex];
                if (preview) form.append(addRow(preview,'',false));
                const actions = element('div','bc-list-line');
                actions.append(button(preview ? '加入片单' : '解析',
                    preview ? ()=>send('confirm') : parse,'bc-list-main',state.writable),button('取消',()=>send('cancel')));
                form.append(actions);
                ui.body.append(form);
            }
            if (state.notice) ui.body.append(label(state.notice));
            if (state.current) ui.body.append(label('当前播放'),addRow(state.current,state.currentState,true));
            if (state.canRetry) {
                const recovery = element('div','bc-list-line');
                recovery.append(button('重试',()=>send('retry')));
                if (state.canSkip) recovery.append(button('跳过',()=>send('skip')));
                ui.body.append(recovery);
            }
            const heading = element('div','bc-list-line bc-list-between');
            heading.append(label('接下来'),label(String(state.rows.length) + ' 部'));
            ui.body.append(heading);
            if (!state.rows.length) ui.body.append(label(state.emptyText));
            for (const entry of state.rows) {
                const row = addRow(entry.entry,entry.nextLabel,false);
                ui.body.append(row);
                if (!entry.canEdit) continue;
                const menu = element('div','bc-list-line bc-list-menu');
                menu.hidden = true;
                const command = type=>()=>send(type,{index:entry.index,revision:state.revision});
                const more = button('⋮',()=>{menu.hidden = !menu.hidden; more.setAttribute('aria-expanded',String(!menu.hidden));});
                more.setAttribute('aria-label','操作 ' + entry.entry.title);
                more.setAttribute('aria-expanded','false');
                row.append(more);
                menu.append(button('立即播放',command('play')),button('上移',command('up'),null,entry.canMoveUp),
                    button('下移',command('down'),null,entry.canMoveDown),button('移出片单',command('remove')));
                ui.body.append(menu);
            }
            ui.footer.replaceChildren();
            if (state.canEdit && !state.adding)
                ui.footer.append(button('＋ 添加视频',()=>send('add'),'bc-list-main',state.writable));
            ui.body.scrollTop = scroll;
            if (ui.input && !ui.panel.hidden && (keepFocus || !draft)) ui.input.focus({preventScroll:true});
            return true;
        })()
        """;
}
