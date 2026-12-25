using System;
using System.Text;
using HarmonyLib;
using ProsperCraft;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using HearthAndHold.Items;
using Vintagestory.API.Datastructures;
class Program {
 static string raw="A sealed charter. At least {0} blocks.";
 static bool Match(ref string __result) {__result=raw;return false;}
 static bool Translate(object[] __1,ref string __result) {__result=string.Format(raw,__1);return false;}
 static bool BaseTooltip(Item __instance,StringBuilder __1) {
    __1.Append("Debug\n").Append(__instance.GetItemDescText()).Append("Mod: Hearth & Hold\n");
    return false;
 }
 static void Main() {
   var h=new Harmony("test.charter");
   h.Patch(AccessTools.Method(typeof(Lang),"GetMatching"),prefix:new HarmonyMethod(typeof(Program),"Match"));
   h.Patch(AccessTools.Method(typeof(Lang),"Get"),prefix:new HarmonyMethod(typeof(Program),"Translate"));
   h.Patch(AccessTools.DeclaredMethod(typeof(Item),"GetHeldItemInfo"),prefix:new HarmonyMethod(typeof(Program),"BaseTooltip"));
   Item item=new ItemTownCharter {Code=new AssetLocation("hearthandhold:towncharter")};
   string Draw(){var text=new StringBuilder();item.GetHeldItemInfo(null,text,null,false);return text.ToString();}
   foreach(int n in new[]{200,375}){
     if(n!=200)item.Attributes=JsonObject.FromJson("{spacing:375}");
     string expected="Debug\nMod: Hearth & Hold\n"+string.Format(raw,n)+"\n";
     string before=Draw();
     if(before!=expected.Insert(6,raw+"\n"))throw new Exception(before);
     var fix=new CharterTooltip(); try {
       fix.Attach(item.GetType());
       if(Draw()!=expected)throw new Exception(Draw());
       Console.WriteLine(Draw());
     } finally { fix.Dispose(); }
     if(Draw()!=before)throw new Exception("Unpatch failed");
   }
   foreach(string original in new[]{"Single\n","Other\nSingle\n","Single\nMod\nSingle\n"}){
     var text=new StringBuilder(original);
     CharterTooltip.RemoveDuplicate(text,"Single\n","Single");
     if(text.ToString()!=original.Replace("Single\nMod\n","Mod\n"))throw new Exception(text.ToString());
   }
   Console.WriteLine("Passed");
 }
}
