// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.ProtocolGen;

namespace WinFormsNT.Designer.Protocol.Tests;

/// <summary>
///  The .NET half of the cross-language round-trip: the committed fixtures in shared/protocol-ts are what .NET
///  produces, and .NET reads them back unchanged. The TypeScript half is shared/protocol-ts/test.
/// </summary>
public class FixtureTests
{
    private static readonly string s_fixtures = Path.Combine(Generator.FindRepoRoot(), "shared", "protocol-ts", "fixtures");

    public static TheoryData<string, string> MessageFixtures()
    {
        TheoryData<string, string> data = [];
        foreach ((string key, RpcMethodInfo _, Type type) in Samples.MethodParts())
        {
            data.Add(key, type.AssemblyQualifiedName!);
        }

        return data;
    }

    [Fact]
    public void GeneratedFiles_AreUpToDate()
    {
        string outputRoot = Path.Combine(Generator.FindRepoRoot(), Generator.OutputFolder);
        string[] stale = [.. Generator.Generate()
            .Where(kv => !File.Exists(Path.Combine(outputRoot, kv.Key)) || !File.ReadAllBytes(Path.Combine(outputRoot, kv.Key)).AsSpan().SequenceEqual(kv.Value))
            .Select(kv => kv.Key)];

        Assert.True(stale.Length == 0, "Out of date (run dotnet run --project tools/ProtocolGen): " + string.Join(", ", stale));
    }

    [Theory]
    [MemberData(nameof(MessageFixtures))]
    public void MessageFixture_DeserializesAndSerializesIdentically(string key, string typeName)
    {
        Type type = Type.GetType(typeName, throwOnError: true)!;
        string path = Path.Combine(s_fixtures, "messages", key.Replace('/', '-') + ".json");
        string json = File.ReadAllText(path, Encoding.UTF8).TrimEnd('\n');

        object value = ProtocolJson.Deserialize(json, type)!;

        Assert.IsType(type, value);
        Assert.Equal(json, ProtocolJson.Serialize(value, type));
    }

    [Fact]
    public void EveryMethodPart_HasASample()
    {
        Assert.All(Samples.MethodParts(), part => Assert.True(Samples.ByType.ContainsKey(part.Type), $"No sample for {part.Type.Name}"));
    }

    [Fact]
    public void EveryContractType_IsRegisteredInTheJsonContext()
    {
        foreach (RpcMethodInfo method in RpcMethods.All)
        {
            foreach (Type? type in new[] { method.ParamsType, method.ResultType })
            {
                if (type is not null)
                {
                    Assert.True(ProtocolJsonContext.Default.GetTypeInfo(type) is not null, $"{type.Name} ({method.Name}) is not in ProtocolJsonContext.");
                }
            }
        }
    }
}
