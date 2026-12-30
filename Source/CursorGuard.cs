using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CursorStudio {
// Only the tray process runs the guard. It compares shared Win32 system cursors,
// not the current window's cursor (which an application can legitimately draw itself).
sealed class CursorReadException:InvalidOperationException {
 public CursorReadException(string role,string operation):base(L.T("无法读取系统指针：")+role+" ("+operation+")"){}
}
sealed class CursorReloadException:InvalidOperationException {
 public CursorReloadException(string role):base(L.T("重载后系统指针图案仍不匹配：")+role){}
}

sealed class CursorGuard {
 readonly CursorImages images=new CursorImages();

 public bool Reconcile(Theme theme,int pixels){return Reconcile(theme,pixels,false);}
 public bool Reconcile(Theme theme,int pixels,bool verifyReload){
  var paths=Native.Paths(theme);
  bool changed=!Native.SavedMatches(theme,paths);
  if(changed)Native.Apply(theme);
  if(Native.LiveSize()!=pixels){Native.SetSize(pixels);changed=true;}
  string role=images.FindMismatch(paths);
  if(role!=null){
   // A delayed check must not start a second reload for the same incident.
   if(verifyReload&&!changed)throw new CursorReloadException(role);
   Native.Reload();
   if(Native.LiveSize()!=pixels)Native.SetSize(pixels);
   string remaining=images.FindMismatch(paths);
   if(remaining!=null)throw new CursorReloadException(remaining);
   if(Native.LiveSize()!=pixels)throw new InvalidOperationException(L.T("重载后系统指针大小仍不匹配。"));
   changed=true;
  }
  return changed;
 }
}

sealed class CursorImages {
 [StructLayout(LayoutKind.Sequential)]struct IconInfo {public int Icon;public uint X,Y;public IntPtr Mask,Color;}
 [StructLayout(LayoutKind.Sequential)]struct BitmapInfo {public int Type,Width,Height,Stride;public ushort Planes,Bits;public IntPtr Data;}
 [DllImport("user32.dll")]static extern bool GetIconInfo(IntPtr cursor,out IconInfo info);
 [DllImport("gdi32.dll",EntryPoint="GetObjectW")]static extern int GetBitmap(IntPtr bitmap,int size,out BitmapInfo info);
 [DllImport("gdi32.dll")]static extern int GetBitmapBits(IntPtr bitmap,int size,[Out]byte[] bytes);
 [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr bitmap);
 static readonly int InfoSize=Marshal.SizeOf(typeof(BitmapInfo));
 byte[] left=new byte[0],right=new byte[0];

 public string FindMismatch(Dictionary<string,string> paths){
  return StableMismatch(()=>Scan(paths));
 }
 // A transient read error carries no evidence that Windows changed a cursor.
 // Only two consecutive observations of the same role justify a reload.
 internal static string StableMismatch(Func<string> scan){
  string previous=null;
  for(int attempt=0;attempt<3;attempt++){
   string role;
   try{role=scan();}
   catch(CursorReadException){
    if(attempt==2)throw;
    previous=null;
    continue;
   }
   if(role==null||role==previous)return role;
   previous=role;
  }
  throw new CursorReadException(previous,L.T("连续检查结果不一致"));
 }
 string Scan(Dictionary<string,string> paths){
  for(int i=0;i<Native.Roles.Length;i++){
   string role=Native.Roles[i],path=paths[role];
   // Windows exposes IDC_PERSON but does not apply this role's saved file on reload.
   // Keep its saved path protected without treating the built-in live graphic as drift.
   if(role=="Person")continue;
   // Empty roles are left to Windows and have no file to compare against.
   if(path!=""&&!Matches(role,Native.Ids[i],path))return role;
  }
  return null;
 }
 bool Matches(string role,int id,string path){
  IconInfo actual;
  IntPtr live=Native.LoadCursorW(IntPtr.Zero,new IntPtr(id));
  if(live==IntPtr.Zero)throw new CursorReadException(role,"LoadCursorW");
  if(!GetIconInfo(live,out actual))throw new CursorReadException(role,"GetIconInfo/live");
  try{
   BitmapInfo size;
   if(GetBitmap(actual.Color!=IntPtr.Zero?actual.Color:actual.Mask,InfoSize,out size)==0)throw new CursorReadException(role,"GetObjectW/live");
   int height=actual.Color!=IntPtr.Zero?size.Height:size.Height/2; // monochrome AND/XOR masks are stacked
   IntPtr cursor=Native.LoadImageW(IntPtr.Zero,path,2,size.Width,height,16);
   if(cursor==IntPtr.Zero)throw new CursorReadException(role,"LoadImageW");
   try{
    IconInfo expected;
    if(!GetIconInfo(cursor,out expected))throw new CursorReadException(role,"GetIconInfo/file");
    try{return actual.X==expected.X&&actual.Y==expected.Y&&SameBitmap(role,actual.Color,expected.Color)&&SameBitmap(role,actual.Mask,expected.Mask);}
    finally{Free(expected);}
   }finally{Native.DestroyCursor(cursor);}
  }finally{Free(actual);}
 }
 static void Free(IconInfo info){if(info.Color!=IntPtr.Zero)DeleteObject(info.Color);if(info.Mask!=IntPtr.Zero)DeleteObject(info.Mask);}
 bool SameBitmap(string role,IntPtr a,IntPtr b){
  if(a==IntPtr.Zero||b==IntPtr.Zero)return a==b;
  BitmapInfo x,y;
  if(GetBitmap(a,InfoSize,out x)==0||GetBitmap(b,InfoSize,out y)==0)throw new CursorReadException(role,"GetObjectW");
  if(x.Width!=y.Width||x.Height!=y.Height||x.Stride!=y.Stride||x.Planes!=y.Planes||x.Bits!=y.Bits)return false;
  int count=checked(x.Stride*x.Height);
  if(left.Length<count){left=new byte[count];right=new byte[count];}
  if(GetBitmapBits(a,count,left)!=count||GetBitmapBits(b,count,right)!=count)throw new CursorReadException(role,"GetBitmapBits");
  for(int i=0;i<count;i++)if(left[i]!=right[i])return false;
  return true;
 }
}
}
