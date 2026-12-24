// The bridge's contract: the messages of shared/web-client/test/hostbridge.fixtures.json,
// which the client's tests and the other hosts' read too. This host takes the client's valid messages it handles,
// ignores every other, and writes its own messages as the fixtures have them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public class BridgeFixturesTests
    {
        /// <summary>The client's messages this host handles.</summary>
        private static readonly string[] s_handled = { "ready", "sourceChanged", "openFile", "openDesigner", "toolWindow", "tool", "addTool", "viewReady", "timings", "diagnostics", "selectionBounds", "buildProgress", "notice", "noticeCleared", "restart", "nativeDialog", "saveRequested", "commandStates" };

        /// <summary>The client's messages this host has no use for: ignored, as a type it does not know.</summary>
        private static readonly string[] s_ignored = { "dirtyChanged", "editorDialog", "editorDialogClosed", "editorDialogRoom", "nativeDialogClosed", "toolDrag", "toolDrop" };

        /// <summary>The host's messages this one never sends: toolDrag, Rider's, and toolDrop and editorDialog, VS Code's.</summary>
        private static readonly string[] s_notSent = { "editorDialog", "toolDrag", "toolDrop" };

        private sealed class Fixture
        {
            public Fixture(string name, bool valid, JToken message)
            {
                Name = name;
                Valid = valid;
                Message = message;
            }

            public string Name { get; }
            public bool Valid { get; }
            public JToken Message { get; }
            public string? Type => Message is JObject o && o["type"]?.Type == JTokenType.String ? (string)o["type"]! : null;
            public string Json => Message.ToString(Formatting.None);
        }

        private static IReadOnlyList<Fixture> Fixtures(string direction)
        {
            DirectoryInfo? folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "shared", "web-client", "test", "hostbridge.fixtures.json")))
            {
                folder = folder.Parent;
            }

            Assert.True(folder != null, "shared/web-client/test/hostbridge.fixtures.json was not found above the tests.");
            using var reader = new JsonTextReader(new StringReader(File.ReadAllText(Path.Combine(folder!.FullName, "shared", "web-client", "test", "hostbridge.fixtures.json")))) { DateParseHandling = DateParseHandling.None };
            return ((JArray)JToken.ReadFrom(reader)[direction]!).Select(f => new Fixture((string)f["name"]!, (bool)f["valid"]!, f["message"]!)).ToList();
        }

        [Fact]
        public void ToHost_TakesTheValidMessagesItHandles_AndIgnoresTheOthers()
        {
            IReadOnlyList<Fixture> fixtures = Fixtures("toHost");
            Assert.NotEmpty(fixtures);
            foreach (Fixture fixture in fixtures)
            {
                JObject? taken = Messages.ToHost(fixture.Json);
                if (fixture.Valid && s_handled.Contains(fixture.Type))
                {
                    Assert.True(taken != null, $"\"{fixture.Name}\" was not taken.");
                    Assert.True(JToken.DeepEquals(fixture.Message, taken), $"\"{fixture.Name}\" was changed.");
                }
                else
                {
                    Assert.True(taken == null, $"\"{fixture.Name}\" was taken.");
                }
            }
        }

        [Fact]
        public void ToHost_EveryTypeOfTheClientIsHandledOrIgnoredOnPurpose()
        {
            // A message added to the bridge fails here until this host handles it or says it does not.
            string[] types = Fixtures("toHost").Where(f => f.Valid).Select(f => f.Type!).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToArray();
            Assert.Equal(s_handled.Concat(s_ignored).OrderBy(t => t, StringComparer.Ordinal), types);
        }

        [Fact]
        public void ToHost_ReadsASourceChangesEdits()
        {
            Fixture fixture = Fixtures("toHost").Single(f => f.Name == "sourceChanged");
            IReadOnlyList<TextEdit> edits = Messages.Edits(Messages.ToHost(fixture.Json)!);
            JArray expected = (JArray)fixture.Message["edits"]!;
            Assert.Equal(expected.Count, edits.Count);
            for (int i = 0; i < edits.Count; i++)
            {
                Assert.Equal((int)expected[i]["start"]!, edits[i].Start);
                Assert.Equal((int)expected[i]["end"]!, edits[i].End);
                Assert.Equal((string)expected[i]["newText"]!, edits[i].NewText);
            }
        }

        [Fact]
        public void ToHost_KeepsATextThatReadsAsADate()
        {
            JObject message = Messages.ToHost("{\"type\":\"sourceChanged\",\"path\":\"F.Designer.cs\",\"edits\":[{\"start\":1,\"end\":1,\"newText\":\"2026-11-23T10:00:00+02:00\"}]}")!;
            Assert.Equal("2026-11-23T10:00:00+02:00", Messages.Edits(message).Single().NewText);
        }

        [Fact]
        public void FromHost_WritesEveryValidMessageAsTheFixturesHaveIt()
        {
            // Every message of a host: this one sends them all (settings: step 13; buildState and readOnly: step 16).
            IReadOnlyList<Fixture> fixtures = Fixtures("fromHost").Where(f => f.Valid && !s_notSent.Contains(f.Type)).ToList();
            Assert.NotEmpty(fixtures);
            foreach (Fixture fixture in fixtures)
            {
                JObject m = (JObject)fixture.Message;
                // A message added to the bridge fails here until this host writes it.
                string written = fixture.Type switch
                {
                    "reload" => Messages.Reload((string)m["path"]!, (string)m["text"]!),
                    "command" => Messages.Command((string)m["commandId"]!),
                    "save" => Messages.Save(),
                    "active" => Messages.Active(),
                    "cancelBuild" => Messages.CancelBuild(),
                    "tool" => Messages.Tool((string?)m["itemId"]),
                    "addTool" => Messages.AddTool((string)m["itemId"]!),
                    "theme" => Messages.Theme(
                        (string)m["theme"]!,
                        (m["colors"] as JObject)?.Properties().ToDictionary(p => p.Name, p => (string)p.Value!),
                        (string?)m["font"]?["family"],
                        (int?)m["font"]?["size"]),
                    "settings" => Messages.Settings((int?)m["gridSize"], (bool?)m["snapToGrid"], (bool?)m["modernCode"]),
                    "buildState" => Messages.BuildState((bool)m["building"]!),
                    "readOnly" => Messages.ReadOnly((bool)m["readOnly"]!, (string?)m["reason"]),
                    _ => throw new Xunit.Sdk.XunitException($"This host has no writer for \"{fixture.Type}\" (\"{fixture.Name}\")."),
                };
                Assert.True(JToken.DeepEquals(m, Messages.Parse(written)), $"\"{fixture.Name}\" was written as {written}.");
            }
        }
    }
}
