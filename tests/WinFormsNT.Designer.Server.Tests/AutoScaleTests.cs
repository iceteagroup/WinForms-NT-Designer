// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  a form whose AutoScaleDimensions differ from the current font's (made with another font or DPI, such as
///  Visual Studio's older 6F, 13F) is designed in its code's coordinates: it is not auto-scaled at design time, so a
///  control is where its code says, and a click places a new one where the click was.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class AutoScaleTests : FormServerTests
{
    private void ScaleFromAnotherFont()
    {
        string path = Path.Combine(_sample.Directory, "AboutForm.Designer.cs");
        string text = File.ReadAllText(path);
        Assert.Contains("new System.Drawing.SizeF(7F, 15F)", text, StringComparison.Ordinal);
        File.WriteAllText(path, text.Replace("new System.Drawing.SizeF(7F, 15F)", "new System.Drawing.SizeF(6F, 13F)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFormFromAnotherFont_IsDesignedInItsCodesCoordinates()
    {
        ScaleFromAnotherFont();
        (TestClient client, int documentId, string root) = await OpenAsync("AboutForm");
        await using (client)
        {
            Documents.DesignerFile file = _server.Documents.Find(documentId)!.File!;

            // The logo is at its code's (12, 12), 64 x 64: not scaled by 7/6 and 15/13.
            System.Windows.Forms.Control logo = (System.Windows.Forms.Control)(await Find(file, "logoPicture"))!;
            Assert.Equal(new System.Drawing.Rectangle(12, 12, 64, 64), await Core.Platform.UiThread.Current.InvokeAsync(() => logo.Bounds));

            // A check box placed at a point of the form's client area is written at that point.
            System.Windows.Forms.Form form = (System.Windows.Forms.Form)file.Design!.Root;
            System.Drawing.Rectangle area = await Core.Platform.UiThread.Current.InvokeAsync(() => Documents.DesignSnapLines.ClientBounds(form, _server.Documents.Find(documentId)!.Form));
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.CheckBox", bounds = new { x = area.X + 150, y = area.Y + 90, width = 0, height = 0 }, parentId = root });
            string name = added.GetProperty("componentId").GetString()!;
            Assert.Contains($"this.{name}.Location = new System.Drawing.Point(150, 90);", Text(documentId), StringComparison.Ordinal);
            System.Windows.Forms.Control box = (System.Windows.Forms.Control)(await Find(file, name))!;
            Assert.Equal(new System.Drawing.Point(150, 90), await Core.Platform.UiThread.Current.InvokeAsync(() => box.Location));

            // The code keeps its AutoScaleDimensions.
            Assert.Contains("this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);", Text(documentId), StringComparison.Ordinal);
        }
    }

    private const string Notice = Documents.DocumentHost.AutoScaleNoticeCode;

    private void Rewrite(string form, string old, string replacement)
    {
        string path = Path.Combine(_sample.Directory, form + ".Designer.cs");
        string text = File.ReadAllText(path);
        Assert.Contains(old, text, StringComparison.Ordinal);
        File.WriteAllText(path, text.Replace(old, replacement, StringComparison.Ordinal));
    }

    private const string CorpusScale = "new System.Drawing.SizeF(7F, 15F)";

    /// <summary>What a container with <paramref name="font"/> has for <c>AutoScaleDimensions</c> in this process.</summary>
    private static Task<System.Drawing.SizeF> MeasuredScaleAsync(string font, float size) => Core.Platform.UiThread.Current.InvokeAsync(() =>
    {
        using System.Drawing.Font own = new(font, size);
        using System.Windows.Forms.ContainerControl container = new() { AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font, Font = own };
        return container.CurrentAutoScaleDimensions;
    });

    private static string Code(System.Drawing.SizeF size)
        => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"new System.Drawing.SizeF({size.Width}F, {size.Height}F)");

    private static string Shown(System.Drawing.SizeF size)
        => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{size.Width:0.##} x {size.Height:0.##}");

    /// <summary>Opens a form and gives the diagnostics its load answered.</summary>
    private async Task<(TestClient Client, int DocumentId, JsonElement[] Diagnostics)> OpenWithDiagnosticsAsync(string form)
    {
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);
        JsonElement opened = await CallAsync(client, "document/open", new { path = form + ".cs" });
        return (client, opened.GetProperty("documentId").GetInt32(), [.. opened.GetProperty("diagnostics").EnumerateArray()]);
    }

    private static JsonElement[] Notices(IEnumerable<JsonElement> diagnostics) => [.. diagnostics.Where(d => d.GetProperty("code").GetString() == Notice)];

    /// <summary>
    ///  a form saved at another scale says so when it loads, once, as an Info
    ///  diagnostic at the statement; it says so again after each reload, and no longer once the code has the
    ///  designer's dimensions.
    /// </summary>
    [Fact]
    public async Task AFormSavedAtAnotherScale_GetsTheNotice()
    {
        // The default font's dimensions are 7 x 15 whatever this machine's font measures.
        System.Drawing.SizeF designer = new(7, 15), other = new(6, 13);
        Rewrite("AboutForm", CorpusScale, Code(other));
        (TestClient client, int documentId, JsonElement[] diagnostics) = await OpenWithDiagnosticsAsync("AboutForm");
        await using (client)
        {
            JsonElement notice = Assert.Single(Notices(diagnostics));
            Assert.Equal("info", notice.GetProperty("severity").GetString());
            string message = notice.GetProperty("message").GetString()!;
            Assert.Contains($"AutoScaleDimensions {Shown(other)}", message, StringComparison.Ordinal);
            Assert.Contains($"the designer's are {Shown(designer)}", message, StringComparison.Ordinal);
            Assert.Equal(Path.Combine(_sample.Directory, "AboutForm.Designer.cs"), notice.GetProperty("path").GetString());
            string[] lines = Text(documentId).Split('\n');
            Assert.Contains($"this.AutoScaleDimensions = {Code(other)};", lines[notice.GetProperty("line").GetInt32() - 1], StringComparison.Ordinal);

            // An edit reloads the form: the notice is still there, once.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "logoPicture" }, name = "Visible", value = false });
            Assert.Single(Notices(Params(await client.WaitForNotificationAsync("diagnostics/update")).GetProperty("diagnostics").EnumerateArray()));

            // The code is given the designer's dimensions (as the IDE's editor would): the notice goes.
            string text = Text(documentId).Replace(Code(other), Code(designer), StringComparison.Ordinal);
            client.Notifications.Clear();
            await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, "AboutForm.Designer.cs"), text });
            Assert.Empty(Notices(Params(await client.WaitForNotificationAsync("diagnostics/update")).GetProperty("diagnostics").EnumerateArray()));
        }
    }

    /// <summary>
    ///  The corpus as it is: its forms were saved with the default font (7 x 15) and none has the notice, on any
    ///  machine (the default font is not measured); nor has a form without the statement.
    /// </summary>
    [Fact]
    public async Task FormsAtTheDesignersScale_GetNone()
    {
        foreach (string form in new[] { "AboutForm", "LoginForm", "LayoutForm", "InheritedForm" })
        {
            (TestClient client, _, JsonElement[] diagnostics) = await OpenWithDiagnosticsAsync(form);
            await using (client)
            {
                Assert.Empty(Notices(diagnostics));
            }
        }
    }

    /// <summary>A form that does not scale (AutoScaleMode None) has no notice whatever its dimensions; one that scales by DPI has it when they are not 96.</summary>
    [Fact]
    public async Task TheNotice_FollowsTheFormsAutoScaleMode()
    {
        Rewrite("AboutForm", CorpusScale, "new System.Drawing.SizeF(6F, 13F)");
        Rewrite("AboutForm", "System.Windows.Forms.AutoScaleMode.Font;", "System.Windows.Forms.AutoScaleMode.None;");
        Rewrite("LoginForm", CorpusScale, "new System.Drawing.SizeF(120F, 120F)");
        Rewrite("LoginForm", "System.Windows.Forms.AutoScaleMode.Font;", "System.Windows.Forms.AutoScaleMode.Dpi;");
        Rewrite("LayoutForm", CorpusScale, "new System.Drawing.SizeF(96F, 96F)");
        Rewrite("LayoutForm", "System.Windows.Forms.AutoScaleMode.Font;", "System.Windows.Forms.AutoScaleMode.Dpi;");

        (TestClient none, _, JsonElement[] diagnostics) = await OpenWithDiagnosticsAsync("AboutForm");
        await using (none)
        {
            Assert.Empty(Notices(diagnostics));
        }

        (TestClient dpi, _, diagnostics) = await OpenWithDiagnosticsAsync("LoginForm");
        await using (dpi)
        {
            Assert.Contains("AutoScaleDimensions 120 x 120; the designer's are 96 x 96", Assert.Single(Notices(diagnostics)).GetProperty("message").GetString(), StringComparison.Ordinal);
        }

        (TestClient same, _, diagnostics) = await OpenWithDiagnosticsAsync("LayoutForm");
        await using (same)
        {
            Assert.Empty(Notices(diagnostics));
        }
    }

    /// <summary>
    ///  A form that sets its own font is compared with that font's dimensions, measured: saved with them it has no
    ///  notice, saved with the default font's it has one (when the two differ on this machine).
    /// </summary>
    [Fact]
    public async Task AFormWithItsOwnFont_IsComparedWithThatFontsDimensions()
    {
        System.Drawing.SizeF own = await MeasuredScaleAsync("Tahoma", 8.25f);
        const string Statement = "            this.AutoScaleDimensions = ";
        const string Font = "            this.Font = new System.Drawing.Font(" + "\"Tahoma\"" + ", 8.25F);\n";
        Rewrite("AboutForm", Statement + CorpusScale, Font + Statement + Code(own));
        Rewrite("LoginForm", Statement + CorpusScale, Font + Statement + CorpusScale);

        (TestClient matching, _, JsonElement[] diagnostics) = await OpenWithDiagnosticsAsync("AboutForm");
        await using (matching)
        {
            Assert.Empty(Notices(diagnostics));
        }

        (TestClient other, _, diagnostics) = await OpenWithDiagnosticsAsync("LoginForm");
        await using (other)
        {
            if (Code(own) == CorpusScale)
            {
                Assert.Empty(Notices(diagnostics));
            }
            else
            {
                Assert.Contains($"AutoScaleDimensions 7 x 15; the designer's are {Shown(own)}", Assert.Single(Notices(diagnostics)).GetProperty("message").GetString(), StringComparison.Ordinal);
            }
        }
    }
}
