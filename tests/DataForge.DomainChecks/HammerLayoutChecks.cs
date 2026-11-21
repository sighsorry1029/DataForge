using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

// Exercise the codec and the catalog comparison in the merged DLL without a Unity scene.
internal static class HammerLayoutChecks
{
    internal static void Run(Assembly mod)
    {
        const BindingFlags members = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic;
        var type = mod.GetType("DataForge.HammerLayout", true)!;
        var parse = type.GetMethod("Parse", members)!;
        object Read(string yaml) => parse.Invoke(null, new object[] { yaml })!;
        string Write(object layout) => (string)type.GetMethod("Serialize", members)!.Invoke(layout, null)!;
        object Tool(object layout) => ((IDictionary)type.GetField("Tools", members)!.GetValue(layout)!)["Hammer"]!;
        int checks = 0;
        void Check(bool condition, string reason) { if (!condition) throw new Exception(reason); ++checks; }
        void Reject(string yaml)
        {
            try { Read(yaml); }
            catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { ++checks; return; }
            throw new Exception("Invalid layout accepted: " + yaml);
        }

        IList Rows(object doc) => (IList)Tool(doc).GetType().GetField("Tabs", members)!.GetValue(Tool(doc))!;
        string Id(object tab) => (string)tab.GetType().GetField("Id", members)!.GetValue(tab)!;
        string[] Pieces(object doc, string id)
        {
            var tab = Rows(doc).Cast<object>().Single(t => Id(t) == id);
            return ((IEnumerable<string>)tab.GetType().GetField("Pieces", members)!.GetValue(tab)!).ToArray();
        }
        HashSet<string> Catalog(object doc) => (HashSet<string>)type.GetMethod("Catalog", members)!.Invoke(doc, null)!;
        void Update(object doc, object source, object original, bool sameRole = true) =>
            type.GetMethod("Reconcile", members)!.Invoke(doc, new object?[] { source, original, source, sameRole, false, null });

        Check(Catalog(Read("{}")).Count == 0, "{} requests a fresh layout");
        Reject("");
        Reject("# interrupted save");
        Reject("null");
        Reject("Hammer: [Furniture]");
        Reject("Hammer: {import: [Hammer]}");
        Reject("Hammer: {import: [Source]}\nHoe: {import: [source]}");
        Reject("Hammer: {tabs: [{id: Decor}, {id: Decor}]}");
        Reject("Hammer: {tabOrder: [Decor]}");
        Reject("Hammer: {tabs: [{id: Decor, add: [chest]}]}");
        Reject("Hammer: {tabs: [{id: Decor, pieces: [chest, chest]}]}");
        Reject("Hammer: {tabs: [{id: Decor, extra: 1}]}");
        const string advanced = @"Hammer:
  import: [OtherHammer]
  pieceCategories: [{Furniture: OtherHammer}]
  tabs:
    - {id: Storage, label: My Storage, pieces: [chest, gate]}
    - {id: Furniture, pieces: [chest]}
";
        var layout = Read(advanced);
        string wire = Write(layout);
        Check(Write(Read(wire)) == wire && wire.Contains("Furniture: OtherHammer") && wire.Contains("My Storage"),
            "Full layout, manual imports and category rules round trip together");
        Check(Rows(layout).Cast<object>().Select(Id).SequenceEqual(new[]{"Storage", "Furniture"}) &&
            Pieces(layout,"Storage").SequenceEqual(new[]{"chest","gate"}), "Tab and piece order survive serialization");

        var previous = Read(@"Hammer: {showAllOnly: [tagless], tabs: [
          {id: Furniture, pieces: [chest, gate]}, {id: Storage, pieces: [chest]},
          {id: Lighting, pieces: [oldtorch]}, {id: OldMod, pieces: [old]}]}");
        var next = Read(@"Hammer: {showAllOnly: [tagless], tabs: [
          {id: Furniture, pieces: [chest, gate, chair]}, {id: Storage, pieces: [chest]},
          {id: Lighting, pieces: [newtorch]}, {id: Mod, pieces: [banner]}]}");
        var edit = Read(@"Hammer: {tabs: [
          {id: Storage, pieces: [gate,chest]}, {id: EmptyCustom, pieces: [old]},
          {id: Furniture, pieces: []}, {id: OldMod, pieces: [old]}]}");
        Update(edit,next,previous);
        Check(Rows(edit).Cast<object>().Select(Id).SequenceEqual(new[]{"Storage","EmptyCustom","Furniture","Mod"}),
            "Preserve custom/hidden tabs and user order, drop obsolete installed tab, append the new mod tab");
        Check(Pieces(edit,"Furniture").SequenceEqual(new[]{"chair"}) &&
            Pieces(edit,"Storage").SequenceEqual(new[]{"gate","chest"}) && Pieces(edit,"Mod").SequenceEqual(new[]{"banner"}),
            "Add only newly registered pieces, preserving moves and deliberate omissions");
        Check(Pieces(edit,"EmptyCustom").Length == 0 && Catalog(previous).Contains("tagless"), "Preserve custom tab and track unfiltered prefab IDs");
        string accepted = Write(edit);
        Update(edit,next,next);
        Check(accepted == Write(edit), "A repeated reload leaves the edit intact");
        var cleared = Read("Hammer: {tabs: []}");
        Update(cleared,previous,previous);
        Check(Rows(cleared).Count == 0,"An explicitly empty tab list stays empty");
        var removed = Read("Hammer: {tabs: [{id: Mine, pieces: [old]}]}");
        Update(removed,next,previous,false);
        Check(Pieces(removed,"Mine").Contains("old"), "A role change cannot prune a custom placement");

        var import = Read(@"Hammer: {import: [Other], tabs: [{id: Storage, pieces: [chest]}]}
Other: {tabs: [{id: Furniture, pieces: [chair]}]}");
        var installed = Read(@"Hammer: {tabs: [{id: Storage, pieces: [chest]}]}
Other: {tabs: [{id: Furniture, pieces: [chair]}]}");
        var imported = Read(@"Hammer: {tabs: [{id: Storage, pieces: [chest]}, {id: Furniture, pieces: [chair]}]}
Other: {tabs: []}");
        Update(import,imported,installed);
        Check(Pieces(import,"Furniture").SequenceEqual(new[]{"chair"}) && Pieces(import,"Storage").SequenceEqual(new[]{"chest"}),
            "A manual tool transfer lands registered pieces in the destination layout");

        var expanded = Read("Hammer: {tabs: [{id: Storage, pieces: [chest]}, {id: NewFilter, pieces: [chest]}]}");
        var kept = Read("Hammer: {tabs: [{id: Storage, pieces: [chest]}]}");
        Update(kept,expanded,installed);
        Check(Pieces(kept,"NewFilter").SequenceEqual(new[]{"chest"}), "A new provider tab can group an already installed prefab");

        var unavailable = Read("Hammer: {tabs: [{id: Personal, pieces: [chair]}]}");
        var physical = Read("Hammer: {tabs: []}");
        type.GetMethod("Reconcile", members)!.Invoke(unavailable, new object?[] { physical, installed, installed, true, false, null });
        Check(Pieces(unavailable,"Personal").SequenceEqual(new[]{"chair"}), "Temporary availability does not erase an authored placement");
        Console.WriteLine($"Hammer layout: {checks} checks passed.");
    }
}
