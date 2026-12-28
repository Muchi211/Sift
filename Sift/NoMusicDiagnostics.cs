using Microsoft.UI.Xaml.Automation.Peers;
using System.Text.Json;
using Windows.Storage.Streams;

namespace Sift;

internal sealed partial class BrowserWindow
{
    async Task<bool> PressMusicButton(string name)
    {
        static Button? Find(DependencyObject node, string label)
        {
            if (node is Button b && AutomationProperties.GetName(b) == label) return b;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (Find(VisualTreeHelper.GetChild(node, i), label) is Button hit) return hit;
            return null;
        }
        root.UpdateLayout();
        var button = Find(sheet, name);
        if (button is not { IsLoaded: true, IsEnabled: true, ActualWidth: > 0 } ||
            FrameworkElementAutomationPeer.CreatePeerForElement(button) is not ButtonAutomationPeer peer)
            return false;
        peer.Invoke();
        await Task.Delay(140);
        return true;
    }

    // Opt-in test with a fresh profile, the pinned upstream models and a synthetic
    // same-origin WAV. No live media, user pages or system audio capture.
    async Task TestMusicEngine(Action<string, bool> check)
    {
        if (!App.Testing) throw new InvalidOperationException();
        var path = MusicDirectory;
        var archive = await NoMusic.Fetch(lifetime.Token);
        await Task.Run(() => NoMusic.Import(archive, path), lifetime.Token);
        musicFiles = NoMusic.Available(path);
        check("Verified local NoMusic files and default automatic mode", MusicReady && MusicEnabled && !state.NoMusicLite);
        ShowNoMusic();
        await Task.Delay(200);
        check("Automatic mode can be turned off", await PressMusicButton("Turn off") && !store.Load().AutoNoMusic);
        check("The Lite model can be selected while off", await PressMusicButton("Lite") &&
            !store.Load().AutoNoMusic && store.Load().NoMusicLite);
        check("Turn on persists and restores Standard", await PressMusicButton("Turn on") &&
            await PressMusicButton("Standard") && store.Load().AutoNoMusic && !store.Load().NoMusicLite);
        Dismiss(false);
        const string url = "https://sift-audio-test.invalid/";
        const string fixture = """
            <!doctype html><meta charset=utf-8><title>Audio test</title>
            <audio controls loop></audio>
            <script>
            const size = 48000 * 4;
            const raw = new ArrayBuffer(44 + size * 2), view = new DataView(raw);
            const put = (i,s)=>{for(let j=0;j<s.length;j++) view.setUint8(i+j,s.charCodeAt(j));};
            put(0,'RIFF');view.setUint32(4,raw.byteLength-8,true);put(8,'WAVEfmt ');
            view.setUint32(16,16,true);view.setUint16(20,1,true);view.setUint16(22,1,true);
            view.setUint32(24,48000,true);view.setUint32(28,96000,true);
            view.setUint16(32,2,true);view.setUint16(34,16,true);put(36,'data');view.setUint32(40,size*2,true);
            let seed=1357;
            for(let i=0;i<size;i++) {
              seed=(Math.imul(seed,1664525)+1013904223)>>>0;
              view.setInt16(44+i*2, (seed>>>19)-4096,true);
            }
            const sample=URL.createObjectURL(new Blob([raw],{type:'audio/wav'}));
            const player=()=>document.querySelector('audio');
            function prepare() {player().src=sample;player().volume=.04;player().loop=true;}
            function replacePlayer(){player().pause();player().replaceWith(new Audio());prepare();}
            prepare();
            </script>
            """;
        foreach (bool priv in new[] { false, true })
        {
            NewTab("", priv);
            var tab = Current;
            var page = pages[tab.Id];
            try
            {
                await InitializeWeb(page).WaitAsync(TimeSpan.FromSeconds(25));
                var core = page.Core!;
                var label = priv ? "Private" : "Regular";
                using var data = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(data))
                {
                    writer.WriteString(fixture);
                    await writer.StoreAsync();
                    writer.DetachStream();
                }
                core.WebResourceRequested += (_, e) =>
                {
                    if (e.Request.Uri == url)
                    {
                        var response = data.CloneStream();
                        response.Seek(0);
                        e.Response = core.Environment.CreateWebResourceResponse(response, 200, "OK",
                            "Content-Type: text/html\r\nCache-Control: no-store");
                    }
                    else if (e.Request.Uri.StartsWith("http", StringComparison.Ordinal))
                        e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Offline", "");
                };
                async Task Load()
                {
                    var original = page.NavigationId;
                    await Navigate(page, url, true);
                    for (int i = 0; i < 180 && (page.Loading || page.NavigationId == original || page.MusicPending); i++)
                        await Task.Delay(50);
                    check(label + " local test document loaded", core.Source == url && !page.Loading &&
                        await core.ExecuteScriptAsync("typeof player==='function' && isSecureContext") == "true");
                }
                async Task Play(bool replace = false)
                {
                    if (core.Source != url) throw new InvalidOperationException("Test page changed.");
                    // Generate a playback gesture on this synthetic document only.
                    string expression = (replace ? "replacePlayer();" : "") +
                        "player().play().catch(e=>window.playFailure=e.name);document.dispatchEvent(new Event('pointerdown'));true";
                    await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                        JsonSerializer.Serialize(new { expression, userGesture = true }));
                }
                async Task Flow(string step, bool lite)
                {
                    const string k = "window[Symbol.for('sift.NoMusic.v2')]";
                    for (int i = 0; i < 110; i++)
                    {
                        await Task.Delay(90);
                        await ReadMusicStatus(page);
                        if (page.MusicStatus == "on" && !page.MusicPending &&
                            await core.ExecuteScriptAsync(k + "?.lite === " + (lite ? "true" : "false") +
                                " && " + k + ".shared.sources.has(player()) && !player().paused && player().currentTime>0") == "true")
                        {
                            check(label + " " + step, true);
                            return;
                        }
                    }
                    string detail = await core.ExecuteScriptAsync("JSON.stringify([player().readyState,player().paused,player().currentTime,window.playFailure," +
                        k + "?.shared?.ctx?.state," + k + "?.status," + k + "?.lite])");
                    App.TraceCheck("Synthetic player " + page.MusicStatus + " " + detail[..Math.Min(detail.Length, 200)]);
                    check(label + " " + step, false);
                }
                await Load();
                await Play();
                await Flow("automatic Standard audio flow", false);
                SetMusic(true, true);
                await Flow("switch to Lite during playback", true);
                await Play(true);
                await Flow("replacement player resumes filtering", true);
                SetMusic(false, true);
                for (int i = 0; i < 100 && page.MusicPending; i++) await Task.Delay(50);
                check(label + " power off restores the player", !page.MusicAttached && !store.Load().AutoNoMusic &&
                    await core.ExecuteScriptAsync("!player().paused") == "true");
                SetMusic(true, false);
                await Flow("automatic mode re-enabled", false);
                await Load();
                await Play();
                await Flow("reload restores filtering", false);
            }
            finally { tab.Url = ""; CloseTab(tab); }
        }
    }
}
