using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CursorStudio;
using Microsoft.Win32;

// Runs on an interactive Windows desktop without moving the mouse or opening a window.
static class CursorGuardQA {
 [DllImport("user32.dll",SetLastError=true)]static extern bool SetSystemCursor(IntPtr cursor,uint id);
 static void Check(bool value,string test){if(!value)throw new InvalidOperationException(test);}
 static Process Launch(string exe,string mode){return Process.Start(new ProcessStartInfo(exe,mode+" --data-dir \""+Store.Root+"\""){UseShellExecute=false,CreateNoWindow=true});}
 static void Stop(string exe,Process host){if(host==null||host.HasExited)return;using(var request=Launch(exe,"--quit"))Check(request.WaitForExit(8000)&&request.ExitCode==0,"quit request");Check(host.WaitForExit(8000),"tray quit");}
 static bool WaitFor(Func<bool> condition,int timeout){var clock=Stopwatch.StartNew();while(clock.ElapsedMilliseconds<timeout){if(condition())return true;Thread.Sleep(50);}return condition();}
 static void Override(int index){
  IntPtr cursor=Native.LoadCursorFromFileW(Native.DefaultPath("Arrow"));
  Check(cursor!=IntPtr.Zero&&SetSystemCursor(cursor,(uint)Native.Ids[index]),"inject runtime-only overwrite: "+Native.Roles[index]);
 }
 static int Inspect(string output){
  var settings=Store.Load();var theme=settings.Themes.Single(t=>t.Id==settings.ActiveId);var paths=Native.Paths(theme);
  var mismatch=new CursorImages().FindMismatch(paths);int live=Native.LiveSize();bool saved=Native.SavedMatches(theme,paths);
  File.WriteAllText(output,Store.Json.Serialize(new{Theme=theme.Name,Saved=saved,Desktop=theme.Pixels,Live=live,Mismatch=mismatch}));
  return saved&&mismatch==null&&live==theme.Pixels?0:1;
 }
 static int Main(string[] args){
  if(args[0]=="--inspect")return Inspect(args[1]);
  string exe=args[0];Store.Root=Path.GetFullPath(args[1]);string output=Path.Combine(Store.Root,"result.json");
  var result=new Dictionary<string,object>();var before=Backup.Capture(false);int originalSize=Native.DesktopSize();Process host=null;Theme theme=null;int status=1;
  try{
   theme=TestCursors.Create();theme.Name="CursorGuard-QA-"+Guid.NewGuid().ToString("N");theme.Pixels=48;
   var settings=new Settings{Initialized=true,ActiveId=theme.Id,RulesEnabled=false};settings.Themes.Add(theme);Store.Save(settings);
   var paths=Native.Paths(theme);var probe=new CursorImages();var guard=new CursorGuard();
   Native.Apply(theme);
   Check(!guard.Reconcile(theme,48),"healthy 48px theme caused a redundant write or reload: "+probe.FindMismatch(paths));
   Override(0);Check(Native.SavedMatches(theme,paths)&&probe.FindMismatch(paths)=="Arrow","runtime overwrite did not preserve registry");
   Check(guard.Reconcile(theme,48)&&probe.FindMismatch(paths)==null,"runtime-only arrow recovery");
   int wait=Array.IndexOf(Native.Roles,"Wait");Override(wait);
   Check(probe.FindMismatch(paths)=="Wait"&&guard.Reconcile(theme,48)&&probe.FindMismatch(paths)==null,"runtime-only animated role recovery");
   result["runtimeOverrideRecovered"]=true;

   Native.PersistSize(80);Native.SetSize(80);
   Check(guard.Reconcile(theme,32)&&Native.SavedMatches(theme,paths)&&Native.LiveSize()==32,"restore desktop preset while rule requests 32px");
   Check(!guard.Reconcile(theme,32),"healthy rule size caused a redundant write or reload");
   Check(guard.Reconcile(theme,48)&&Native.LiveSize()==48&&Native.SavedMatches(theme,paths),"restore 48px when rule ends");
   using(var key=Registry.CurrentUser.OpenSubKey(Native.CursorKey,true)){key.SetValue("Arrow",Native.DefaultPath("Arrow"));key.SetValue("","Foreign QA scheme");}
   Native.Reload();
   Check(guard.Reconcile(theme,48)&&Native.SavedMatches(theme,paths)&&probe.FindMismatch(paths)==null,"restore externally changed registry and live scheme");
   result["ruleAndDesktopSizesRestored"]=true;result["savedSchemeRestored"]=true;

   // Hosted runners have no guaranteed foreground window for the tray tests.
   if(args.Length>2&&args[2]=="--core-only"){status=0;}
   else{
   host=Launch(exe,"--background");
   var ready=Stopwatch.StartNew();while(!RuntimeIpc.BackgroundAlive()&&!host.HasExited&&ready.ElapsedMilliseconds<6000)Thread.Sleep(25);
   Check(RuntimeIpc.BackgroundAlive()&&!host.HasExited,"tray did not start");
   Thread.Sleep(1200); // inject after the startup check, not during it
   Override(0);Check(probe.FindMismatch(paths)=="Arrow","tray test did not start from a displaced arrow");
   var recovery=Stopwatch.StartNew();while(probe.FindMismatch(paths)!=null&&recovery.ElapsedMilliseconds<6600&&!host.HasExited)Thread.Sleep(100);
   Check(probe.FindMismatch(paths)==null&&Native.SavedMatches(theme,paths)&&Native.LiveSize()==48,"paused rules did not recover the running theme");
   result["pausedRuleRecoveryMs"]=recovery.ElapsedMilliseconds;

   // Match the already focused application; never take focus to exercise the real tray.
   uint pid;Native.GetWindowThreadProcessId(Native.GetForegroundWindow(),out pid);
   using(var front=Process.GetProcessById((int)pid))settings.Rules.Add(new Rule{Target=front.ProcessName,Mode="Name",Pixels=32});
   settings.RulesEnabled=true;Store.Save(settings);
   Check(WaitFor(()=>Native.LiveSize()==32,2800)&&Native.SavedMatches(theme,paths),"tray rule failed for the foreground app or focus changed during the test");
   settings.RulesEnabled=false;Store.Save(settings);
   Check(WaitFor(()=>Native.LiveSize()==48,2800)&&probe.FindMismatch(paths)==null,"tray rule pause did not restore 48px");
   result["liveTrayRuleAndPause"]=true;
   Stop(exe,host);Override(0);Thread.Sleep(5300);
   Check(probe.FindMismatch(paths)=="Arrow","theme was still enforced after tray quit");
   result["quitStopsGuard"]=true;
   using(var restore=Launch(exe,"--restore"))Check(restore.WaitForExit(8000)&&restore.ExitCode==0,"restore command failed");
   Check(Store.Load().ActiveId==""&&Native.DesktopSize()==originalSize,"restore command did not release the selected theme or restore the size");
   result["restoreReleasesTheme"]=true;status=0;
   }
  }catch(Exception e){result["error"]=e.ToString();}
  finally{
   try{Stop(exe,host);Backup.Restore(before);if(theme!=null)using(var key=Registry.CurrentUser.OpenSubKey(Native.CursorKey+@"\Schemes",true))key.DeleteValue(Native.SchemeName(theme),false);}
   catch(Exception e){result["restoreError"]=e.ToString();status=1;}
   if(host!=null)host.Dispose();result["success"]=status==0;File.WriteAllText(output,Store.Json.Serialize(result));
  }
  return status;
 }
}
