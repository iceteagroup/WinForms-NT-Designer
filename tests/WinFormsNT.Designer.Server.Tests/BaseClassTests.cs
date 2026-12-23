// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The classes a new form or user control can inherit from: what is offered, the Inheritance Picker, and the requests the
///  IDE hosts make; and an inherited user control in the designer (CustomerAddressControl derives from AddressControl).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class BaseClassTests : FormServerTests
{
    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token = Token)
    {
        using HttpClient http = new();
        using HttpRequestMessage request = new(method, $"http://127.0.0.1:{_server.Port}{path}");
        request.Headers.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        return await http.SendAsync(request);
    }

    private async Task<(List<string> Names, JsonElement Json)> ListAsync(string kind)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/baseClasses?kind=" + kind);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        return ([.. json.GetProperty("classes").EnumerateArray().Select(c => c.GetProperty("fullName").GetString()!)], json);
    }

    [Fact]
    public async Task TheProjectsFormsAndUserControls_AreListedByKind()
    {
        (List<string> forms, JsonElement json) = await ListAsync("form");
        Assert.Contains("Corpus.InheritedBaseForm", forms);
        Assert.Contains("Corpus.InheritedForm", forms);
        Assert.DoesNotContain("Corpus.AddressControl", forms);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("notice").ValueKind);
        JsonElement first = json.GetProperty("classes")[0];
        Assert.Equal("This project (Corpus.csproj)", first.GetProperty("origin").GetString());
        Assert.Equal("Corpus", first.GetProperty("namespace").GetString());

        (List<string> controls, _) = await ListAsync("userControl");
        Assert.Contains("Corpus.AddressControl", controls);
        Assert.Contains("Corpus.CustomerAddressControl", controls);
        Assert.DoesNotContain("Corpus.InheritedBaseForm", controls);
    }

    /// <summary>
    ///  A form added since the last build is offered (the server builds again), also an internal one; abstract, sealed and
    ///  generic ones and those without a constructor the designer can call are not. A build that fails is said, with the
    ///  classes of the last one.
    /// </summary>
    [Fact]
    public async Task ANewForm_IsOfferedAfterItsBuild_AndAFailedBuildIsSaid()
    {
        string file = Path.Combine(_sample.Directory, "NewBases.cs");
        await File.WriteAllTextAsync(file, """
            namespace Corpus.Added
            {
                internal class InternalForm : System.Windows.Forms.Form { }
                public abstract class AbstractForm : System.Windows.Forms.Form { }
                public sealed class SealedForm : System.Windows.Forms.Form { }
                public class GenericForm<T> : System.Windows.Forms.Form { }
                public class NeedsArgumentForm : System.Windows.Forms.Form { public NeedsArgumentForm(int id) { } }
                public class Outer { public class NestedForm : System.Windows.Forms.Form { } }
            }
            """);
        (List<string> forms, _) = await ListAsync("form");
        Assert.Equal(["Corpus.Added.InternalForm"], forms.Where(f => f.StartsWith("Corpus.Added.", StringComparison.Ordinal)));

        await File.AppendAllTextAsync(file, "this does not compile");
        (forms, JsonElement json) = await ListAsync("form");
        Assert.Contains("Corpus.Added.InternalForm", forms);
        Assert.StartsWith("The project does not build", json.GetProperty("notice").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRequests_NeedTheTokenAndAKind_AndAServerWithoutNativeDialogsOpensNoPicker()
    {
        foreach (string? token in new[] { null, "wrong-token" })
        {
            using HttpResponseMessage list = await SendAsync(HttpMethod.Get, "/baseClasses?kind=form", token);
            Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
            using HttpResponseMessage pick = await SendAsync(HttpMethod.Post, "/baseClasses/pick?kind=form", token);
            Assert.Equal(HttpStatusCode.Unauthorized, pick.StatusCode);
        }

        using HttpResponseMessage noKind = await SendAsync(HttpMethod.Get, "/baseClasses");
        Assert.Equal(HttpStatusCode.BadRequest, noKind.StatusCode);
        using HttpResponseMessage streamed = await SendAsync(HttpMethod.Post, "/baseClasses/pick?kind=form");
        Assert.Equal(HttpStatusCode.NotImplemented, streamed.StatusCode);
    }

    [Fact]
    public async Task ThePicker_FiltersAndChooses()
    {
        BaseClass[] classes = [new("MyApp.BaseForm", "BaseForm", "MyApp", "This project (MyApp.csproj)"), new("Vendor.Shell", "Shell", "Vendor", "NuGet package Vendor.Forms 1.2.0")];
        await UiThread.Current.InvokeAsync(() =>
        {
            using BaseClassDialog dialog = new(BaseClassKind.Form, "CustomerForm", classes, null);
            dialog.Show();
            ListView list = (ListView)dialog.Controls["classes"]!;
            Button ok = (Button)dialog.Controls["ok"]!;
            TextBox filter = (TextBox)dialog.Controls["filter"]!;
            Assert.Equal(2, list.Items.Count);
            Assert.False(dialog.Controls["notice"]!.Visible);
            filter.Text = "nothing like it";
            Assert.Empty(list.Items);
            Assert.False(ok.Enabled);
            filter.Text = "vendor.forms";
            Assert.Equal("Shell", Assert.Single(list.Items.Cast<ListViewItem>()).Text);
            ok.PerformClick();
            Assert.Equal("Vendor.Shell", dialog.Chosen?.FullName);
            Assert.Equal(DialogResult.OK, dialog.DialogResult);
        });
    }

    /// <summary>Each class has its toolbox image; one without, or with one that cannot be read, the generic component's.</summary>
    [Fact]
    public async Task ThePicker_ShowsTheToolboxImages()
    {
        await UiThread.Current.InvokeAsync(() =>
        {
            IReadOnlyList<BaseClass> found = BaseClasses.Find(_server.Project!.Current, BaseClassKind.UserControl);
            BaseClass[] classes = [.. found, new("Vendor.Broken", "Broken", "Vendor", "NuGet package") { Icon = "data:image/png;base64,AAAA" }];
            foreach (ThemeKind theme in new[] { ThemeKind.Light, ThemeKind.Dark })
            {
                using BaseClassDialog dialog = new(BaseClassKind.UserControl, null, classes, null, theme);
                ListView list = (ListView)dialog.Controls["classes"]!;
                Dictionary<string, string> keys = list.Items.Cast<ListViewItem>().ToDictionary(i => i.Text, i => i.ImageKey);
                Assert.Equal(BaseClassDialog.GenericImage, keys["AddressControl"]);
                Assert.Equal(BaseClassDialog.GenericImage, keys["Broken"]);
                Assert.StartsWith("data:image/png;base64,", keys["CustomerAddressControl"], StringComparison.Ordinal);
                using System.Drawing.Bitmap own = new(list.SmallImageList!.Images[keys["CustomerAddressControl"]]!);
                using System.Drawing.Bitmap generic = new(list.SmallImageList.Images[BaseClassDialog.GenericImage]!);
                Assert.Equal(System.Drawing.Color.FromArgb(0x1f, 0x5f, 0xbf).ToArgb(), own.GetPixel(4 * own.Width / 16, own.Height / 2).ToArgb());
                Assert.Equal((theme == ThemeKind.Light ? System.Drawing.Color.FromArgb(0x1f, 0x5f, 0xbf) : System.Drawing.Color.FromArgb(0x6f, 0xa8, 0xff)).ToArgb(), generic.GetPixel(generic.Width / 2, generic.Height / 2).ToArgb());
                Assert.Equal(0, generic.GetPixel(0, 0).A);
            }
        });
    }

    /// <summary>The picker over HTTP, as the IDEs open it: a window of the system, its handle, then the chosen class.</summary>
    [Fact]
    public async Task ThePicker_OpensAsAWindowOfTheSystem()
    {
        DesignPlatform platform = UiThread.Current.Platform;
        platform.NativeDialogs = true;
        try
        {
            if (!await UiThread.Current.InvokeAsync(() => platform.OpensNativeDialogs))
            {
                return; // No desktop session here (Linux without DISPLAY).
            }

            foreach (bool choose in new[] { true, false })
            {
                using HttpClient http = new();
                using HttpRequestMessage request = new(HttpMethod.Post, $"http://127.0.0.1:{_server.Port}/baseClasses/pick?kind=userControl&name=Mine&theme=dark");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
                using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using StreamReader lines = new(await response.Content.ReadAsStreamAsync());
                Assert.NotEqual(0, JsonDocument.Parse((await lines.ReadLineAsync())!).RootElement.GetProperty("dialog").GetInt64());
                using HttpResponseMessage second = await SendAsync(HttpMethod.Post, "/baseClasses/pick?kind=form");
                Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
                await UiThread.Current.InvokeAsync(() =>
                {
                    BaseClassDialog dialog = Application.OpenForms.OfType<BaseClassDialog>().Single();
                    dialog.Controls["filter"]!.Text = "Corpus.AddressControl";
                    ((Button)dialog.Controls[choose ? "ok" : "cancel"]!).PerformClick();
                });
                JsonElement chosen = JsonDocument.Parse((await lines.ReadLineAsync())!).RootElement.GetProperty("baseClass");
                Assert.Equal(choose ? "Corpus.AddressControl" : null, chosen.GetString());
            }
        }
        finally
        {
            platform.NativeDialogs = false;
        }
    }

    /// <summary>An inherited user control opens with the base's controls (private: read-only), and its own can be changed.</summary>
    [Fact]
    public async Task AnInheritedUserControl_OpensWithTheBasesControls()
    {
        (TestClient client, int documentId, _) = await OpenAsync("CustomerAddressControl");
        await using (client)
        {
            var design = _server.Documents.Find(documentId)!.File!.Design!;
            Assert.Equal("Corpus.AddressControl", design.RootType.FullName);
            Assert.Equal(System.ComponentModel.InheritanceLevel.InheritedReadOnly, design.InheritanceOf(design.Find("streetTextBox")!));
            Assert.Equal(System.ComponentModel.InheritanceLevel.NotInherited, design.InheritanceOf(design.Find("countryTextBox")!));
            string original = Text(documentId);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "countryLabel" }, name = "Text", value = "Land:" });
            Assert.Equal(original.Replace("\"Country:\"", "\"Land:\"", StringComparison.Ordinal), Text(documentId));
        }
    }
}
