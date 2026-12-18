using GrimDawnCompanion.Core;
using System.Text.Json;

namespace GrimDawnCompanion.Tests;

public static class McpControlTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
    }

    private sealed class Fake : IMcpSurface
    {
        public int Points, Clicks;
        public bool Right, Changed, Fail, Foreground = true;
        public int Pid = 42;
        public McpScreen Grab(CancellationToken token)
        {
            var buffer = new byte[256*256*4];
            if (Changed)
                for (int i = 30; i < 52; i++) Array.Fill(buffer,(byte)150,(i*256+30)*4,22*4);
            return new(100,Pid,256,256,buffer,() => "ZmFrZQ==");
        }
        public bool Point(McpScreen screen,int x,int y) { Points++; return Foreground; }
        public bool Click(McpScreen screen,int x,int y,bool right)
        {
            if (!Foreground) return false;
            Right = right;
            Clicks++;
            if (Fail) throw new IOException();
            return true;
        }
        public void Settle(CancellationToken token) { }
    }

    public static void Run()
    {
        static void Check(bool ok,string why) { if (!ok) throw new Exception("MCP control test failed: " + why); }
        var surface = new Fake();
        var clock = new Clock();
        var game = new McpControl(surface,true,clock);
        var bag = new McpItem("Bag 1 · 2","boots","","","","",12) { Page = 1, GridX = 1, GridY = 1 };
        var hero = new McpSnapshot(new string('A',64),"A","",24,123,1,1,1,4,false,[bag],[]);
        var stamp = clock.GetUtcNow();
        static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);
        static string Frame(McpReply reply) => JsonSerializer.Deserialize<JsonElement>(reply.Text).GetProperty("frame").GetString()!;
        static string Token(McpReply reply) => JsonSerializer.Deserialize<JsonElement>(reply.Text)
            .GetProperty("result").GetProperty("token").GetString()!;
        McpReply Act(string name,object arg,Func<bool>? check = null) =>
            game.Act(name,Json(arg),hero,stamp,i => "Boots",default,check ?? (() => true));
        string Grab() => Frame(game.Capture(default));
        McpReply Preview(string action = "skill") =>
            Act("preview_action",new { frame=Grab(),action,x=40,y=40,target="Strike" });
        McpReply Gear(string action = "equip",int x=40,int page=1) =>
            Act("preview_action",new { frame=Grab(),action,x,y=40,target="Boots",itemId=McpGear.Id(bag),
                grid=new { left=10,top=10,cell=20,page } });
        McpReply Click(string token,string panel="skills",string observedTarget="Strike",Func<bool>? check=null) =>
            Act("commit_action",new { token,panel,observedTarget },check);

        Check(new McpRegistry().List().Length == 12 && new McpRegistry(true,true,true).List().Length == 16,"tool gates");
        Check(!McpRegistry.Valid("inspect_items","{\"ids\":[]}"), "empty IDs");
        Check(!McpRegistry.Valid("preview_action","{}") && !McpRegistry.Valid("commit_action","{}"),"empty actions");
        Check(Gear(x:72).IsError && Gear(page:2).IsError && Gear("sell").IsError && surface.Points == 0,
            "wrong cell, tab and unknown sale denied before pointing");
        var pending = Token(Preview());
        Check(surface.Clicks == 0 && Click(pending,"vendor").IsError && Click(pending).IsError,"wrong panel consumes token");
        Check(Click(Token(Preview()),observedTarget:"Another").IsError,"different target");
        pending = Token(Preview());
        surface.Changed = true;
        Check(Click(pending).IsError,"changed target");
        surface.Changed = false;
        pending = Token(Preview());
        surface.Pid++;
        Check(Click(pending).IsError,"changed game");
        pending = Token(Preview());
        clock.Seconds += 61;
        Check(Click(pending).IsError,"timeout");
        pending = Token(Preview());
        stamp = clock.GetUtcNow();
        Check(Click(pending).IsError,"autosave invalidation");
        int count = 0;
        Check(Click(Token(Preview()),check:()=>++count == 1).IsError && surface.Clicks == 0,"character switch during capture");
        pending = Token(Preview());
        Check(!Click(pending).IsError && !surface.Right && Click(pending).IsError && surface.Clicks == 1,"one left click");
        Check(Preview().IsError,"no repeat spend");
        Check(!Click(Token(Gear()),"inventory","Boots").IsError && surface.Right && surface.Clicks == 2,"item right click");
        Check(Gear().IsError,"no repeat item");
        clock.Seconds++;
        stamp = clock.GetUtcNow();
        pending = Token(Gear());
        surface.Fail = true;
        var uncertain = Click(pending,"inventory","Boots");
        Check(uncertain.IsError && uncertain.Text.Contains("may have been sent") && Gear().IsError,"partial input");
        surface.Fail = false;
        pending = Token(Preview("devotion"));
        surface.Foreground = false;
        Check(Click(pending,"devotions").IsError && surface.Clicks == 3,"lost focus");
        surface.Foreground = true;
        var first = Grab();
        Grab();
        Check(Act("preview_action",new { frame=first,action="hover",x=40,y=40,target="Test" }).IsError,"old frame");
        var off = new McpControl(surface,false,clock);
        Check(off.Act("preview_action",Json(new {frame=Frame(off.Capture(default)),action="hover",x=40,y=40,target="Test"}),
            hero,stamp,i=>"Test",default,()=>true).IsError,"vision-only access");
        clock.Seconds += 700;
        Check(Preview("attribute").IsError,"stale save");
        var root = Directory.CreateTempSubdirectory("gd-notes-");
        try
        {
            var notes = new McpDecisions(root.FullName);
            Check(notes.Read(hero).Length == 0 && !root.GetFiles().Any(),"no notes created by reading");
            Check(!notes.Append(hero,Json(new { kind="goal",text="Keep these boots" })).IsError,"explicit local note");
            Check(notes.Read(hero).Single().Text == "Keep these boots" && notes.Read(hero with { Id = new string('B',64) }).Length == 0,
                "isolate by character");
            Check(notes.Append(hero,Json(new { kind="goal",text="extra",path="x" })).IsError,"no user-controlled file");
        }
        finally { root.Delete(true); }
    }
}
