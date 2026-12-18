using System.Security.Cryptography;
using System.Text.Json;

namespace GrimDawnCompanion.Core;

public sealed record McpScreen(nint Window, int ProcessId, int Width, int Height, byte[] Bgr32, Func<string> Encode);
public interface IMcpSurface
{
    McpScreen Grab(CancellationToken token);
    bool Point(McpScreen screen, int x, int y);
    bool Click(McpScreen screen, int x, int y, bool right);
    void Settle(CancellationToken token);
}

// Single-use challenges are local to one serialized MCP reader. Never persist images or input.
// A matching hover screenshot verifies visual stability, not the semantics of the panel.
// `companion` says, for a game's process, whether MyGDAssistant's in-game panel or one of its questions can be
// pressed there (OverlayGate.Read). Their pixels belong to the game's picture, and a click on them would
// press them. So while one is up nothing is pointed at and nothing is clicked, and a preview made before
// one was shown is not committed afterwards. Captures are not affected.
public sealed class McpControl(IMcpSurface surface, bool allowInput, TimeProvider? clock = null, Func<int, OverlayGate.State>? companion = null)
{
    private const string PanelUp = "MyGDAssistant's in-game panel or one of its questions is on screen, and a click there would press it. Nothing was pointed at. Ask the player to hide the panel (F9) or answer the question, then capture again.";
    private const string PanelShown = "MyGDAssistant's in-game panel or one of its questions is on screen, or was shown since the preview. Nothing clicked. Once it is hidden, start with a new capture.";
    private readonly TimeProvider _time = clock ?? TimeProvider.System;
    private sealed record View(string Token, long At, McpScreen Image);
    private sealed record Pending(View Preview, string CharacterId, DateTimeOffset Save,
        int X, int Y, bool Right, string Action, string Target, string Panel, string? ItemId, int Showings);
    private readonly HashSet<string> _attempted = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,int> _spent = new();
    private (string Id, DateTimeOffset Stamp)? _budget;

    private static bool GridMatches(JsonElement grid, McpItem item, int x, int y)
    {
        int cell = grid.GetProperty("cell").GetInt32();
        if (item.GridX is not >= 0 || item.GridY is not >= 0 || grid.GetProperty("page").GetInt32() != item.Page) return false;
        long left = grid.GetProperty("left").GetInt32() + (long)item.GridX.Value * cell;
        long top = grid.GetProperty("top").GetInt32() + (long)item.GridY.Value * cell;
        return x >= left && x < left + cell && y >= top && y < top + cell;
    }
    private View? _frame;
    private Pending? _pending;

    private View NewView(McpScreen screen) => new(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
        _time.GetTimestamp(),screen);
    private bool Valid(View? view, string token) => view != null && view.Token == token &&
        _time.GetElapsedTime(view.At) <= TimeSpan.FromSeconds(60);
    private static McpReply Fail(string message) => new(JsonSerializer.Serialize(new { error = message }),true);
    private static McpReply Image(View view, object result) => new(JsonSerializer.Serialize(new
    {
        frame = view.Token, width = view.Image.Width, height = view.Image.Height,
        coordinates = "Physical JPEG pixels from the upper left. Frame expires in 60 seconds.", result
    }),false,view.Image.Encode());

    public McpReply Capture(CancellationToken token)
    {
        _pending = null;
        _frame = null;
        try
        {
            var frame = NewView(surface.Grab(token));
            var reply = Image(frame,new { control = allowInput, source = "Grim Dawn game window" });
            _frame = frame;
            return reply;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return Fail("Could not capture the game window. Restore one Grim Dawn window and try borderless mode.");
        }
    }

    public McpReply Act(string name, JsonElement args, McpSnapshot save, DateTimeOffset stamp,
        Func<McpItem,string> label, CancellationToken token, Func<bool> stillNewest)
    {
        if (!allowInput || name is not ("preview_action" or "commit_action") ||
            !McpRegistry.Valid(name,args.GetRawText())) return Fail("Game input unavailable or invalid arguments.");
        var pending = _pending;
        var frame = _frame;
        _pending = null;
        _frame = null;
        bool attempted = false;
        if (_budget != (save.Id,stamp))
        {
            _attempted.Clear();
            _spent.Clear();
            _budget = (save.Id,stamp);
        }
        try
        {
            token.ThrowIfCancellationRequested();
            if (!stillNewest()) return Fail("Selected character is not the unique newest save. Recheck the game.");
            if (name == "commit_action")
            {
                if (pending == null || !Valid(pending.Preview,args.GetProperty("token").GetString()!)
                    || pending.CharacterId != save.Id || pending.Save != stamp)
                    return Fail("Preview expired, reused or save changed. Start with a new capture.");
                if (args.GetProperty("panel").GetString() != pending.Panel ||
                    !string.Equals(args.GetProperty("observedTarget").GetString()?.Trim(),pending.Target,StringComparison.OrdinalIgnoreCase))
                    return Fail("Observed target or panel differs from the preview. No input sent.");
                var current = surface.Grab(token);
                if (!Stable(pending.Preview.Image,current,pending.X,pending.Y))
                    return Fail("The panel or hovered target changed. Nothing clicked.");
                if (!stillNewest() || !Valid(pending.Preview,pending.Preview.Token))
                    return Fail("Save or preview changed during capture. Inspect the game again.");
                var now = companion?.Invoke(current.ProcessId) ?? default;
                if (now.Blocked || now.Showings != pending.Showings) return Fail(PanelShown);
                token.ThrowIfCancellationRequested();
                attempted = true;
                if (pending.ItemId != null) _attempted.Add(pending.ItemId);
                if (pending.Action is "skill" or "devotion" or "attribute")
                    _spent[pending.Action] = _spent.GetValueOrDefault(pending.Action) + 1;
                if (!surface.Click(current,pending.X,pending.Y,pending.Right))
                    return Fail("Game focus, pointer, window or input state changed. Capture again before continuing.");
                surface.Settle(token);
                var after = NewView(surface.Grab(token));
                var reply = Image(after,new { sent = true, verified = false, character = save.Name,
                    action = pending.Action, target = pending.Target,
                    warning = "One click sent. Check the result in the image. Never assume success or retry blindly." });
                _frame = after;
                return reply;
            }

            string action = args.GetProperty("action").GetString()!, target = args.GetProperty("target").GetString()!;
            int x = args.GetProperty("x").GetInt32(), y = args.GetProperty("y").GetInt32();
            if (frame == null || !Valid(frame,args.GetProperty("frame").GetString()!) ||
                x >= frame.Image.Width || y >= frame.Image.Height)
                return Fail("Stale frame or invalid pixel. Use the newest game capture.");
            var age = _time.GetUtcNow() - stamp;
            if (action is not ("hover" or "navigate") && (age > TimeSpan.FromMinutes(10) || age < -TimeSpan.FromSeconds(5)))
                return Fail("Save too old or future-dated for this change. Wait for a fresh save.");
            int available = action switch
            {
                "skill" => save.SkillPoints, "devotion" => save.DevotionPoints, "attribute" => save.Attributes, _ => int.MaxValue
            };
            if (available <= _spent.GetValueOrDefault(action)) return Fail("No unattempted points left in this saved pool.");
            string panel = action switch
            {
                "sell" => "vendor", "stash" or "withdraw" => "stash", "equip" => "inventory",
                "skill" => "skills", "devotion" => "devotions", "attribute" => "character", _ => "navigation"
            };
            object? item = null;
            string? itemId = null;
            if (McpRegistry.IsItemAction(action))
            {
                string id = args.GetProperty("itemId").GetString()!;
                var matches = save.Items.Where(i => McpGear.Id(i).Equals(id,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if (matches.Length != 1 || !matches[0].Location.StartsWith(action == "withdraw" ? "Stash " : "Bag ",StringComparison.Ordinal))
                    return Fail("Item no longer has the expected unique ID and source.");
                var entry = matches[0];
                if (_attempted.Contains(id)) return Fail("Already attempted this item. Wait for the next save.");
                if (!GridMatches(args.GetProperty("grid"),entry,x,y))
                    return Fail("Use the top-left occupied cell on the item's saved page. Recheck the live bag layout.");
                itemId = id;
                target = label(entry);
                if (action == "sell" && McpGear.ProtectedSale(entry,label))
                    return Fail("Sale blocked for protected or unknown gear. Inspect it manually.");
                item = new { id, name = label(entry), entry.Location, entry.Page, entry.GridX, entry.GridY, entry.Seed };
            }
            var before = surface.Grab(token);
            if (!Stable(frame.Image,before,x,y)) return Fail("Target changed since capture. Recheck the layout.");
            var gate = companion?.Invoke(before.ProcessId) ?? default;
            if (gate.Blocked) return Fail(PanelUp);
            token.ThrowIfCancellationRequested();
            if (!stillNewest() || !Valid(frame,frame.Token) || !surface.Point(before,x,y)) return Fail("Keep Grim Dawn in front, the target visible and all mouse buttons and modifiers released.");
            surface.Settle(token);
            var hovered = surface.Grab(token);
            if (!SameWindow(before,hovered)) return Fail("Game window changed while hovering.");
            var next = NewView(hovered);
            bool right = McpRegistry.IsItemAction(action);
            var preview = NewView(hovered);
            var response = Image(next,new
            {
                character = save.Name, savedAt = stamp, action, target, panel, x, y, item,
                button = action == "hover" ? null : right ? "right" : "left",
                token = action == "hover" ? null : preview.Token,
                warning = "No click yet. Verify the active character, exact tooltip or star and open panel visually. The server cannot verify what the game will do at this pixel."
            });
            _frame = next;
            if (action != "hover") _pending = new Pending(preview,save.Id,stamp,x,y,right,action,target.Trim(),panel,itemId,gate.Showings);
            return response;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return Fail(attempted ? "Input may have been sent. Inspect the game and do not retry automatically."
                : "Game window unavailable or input interrupted. Check the game before continuing.");
        }
    }

    private static bool SameWindow(McpScreen a, McpScreen b) => a.Window == b.Window && a.ProcessId == b.ProcessId
        && a.Width == b.Width && a.Height == b.Height && a.Width > 0 && a.Height > 0;

    private static bool Stable(McpScreen a, McpScreen b, int x, int y)
    {
        if (!SameWindow(a,b) || a.Bgr32.Length != (long)a.Width * a.Height * 4 || a.Bgr32.Length != b.Bgr32.Length)
            return false;
        // Allow a few animated highlights. Check the center separately so a single
        // changed slot cannot disappear into a large, mostly static background.
        bool Compare(int left,int top,int right,int bottom,int stride,int percent)
        {
            int changed = 0, samples = 0;
            for (int row = Math.Max(0,top); row < Math.Min(a.Height,bottom); row += stride)
            for (int col = Math.Max(0,left); col < Math.Min(a.Width,right); col += stride)
            {
                int k = (row * a.Width + col) * 4;
                int delta = 0;
                for (int c = k; c < k + 3; c++) delta += Math.Abs(a.Bgr32[c] - b.Bgr32[c]);
                if (delta > 60) changed++;
                samples++;
            }
            return samples > 0 && changed * 100 <= samples * percent;
        }
        return Compare(x-14,y-14,x+15,y+15,1,6) && Compare(x-88,y-88,x+89,y+89,3,8)
            && Compare(0,0,a.Width,a.Height,16,12);
    }
}
