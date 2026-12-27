using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-16: a check box, a button and a menu take an underscore in a text given as their content for the mark of an access key and leave it
/// out, in WPF and in Avalonia: a body named "part_1" was listed as "part1". The lists of check boxes that show names the user gives show them
/// in a text of their own (the menus: Cadoryx.Tests.Window/NameTextWindowTests.cs and Cadoryx.Tests.Avalonia/Shell/NameTextTests.cs). And in
/// the vault's tables the name keeps some room beside columns that are as wide as their texts.
/// </summary>
public sealed class NameTextXamlTests
{
    private static IEnumerable<XElement> InBothInterfaces(string window,string name,[CallerFilePath] string source="")
    {
        foreach(var view in new[]{$"Cadoryx.wpf/Views/{window}.xaml",$"Cadoryx.Avalonia/Views/{window}.axaml"})
            yield return Assert.Single(XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!,"..",view)).Descendants(),
                e=>e.Attributes().Any(a=>a.Name.LocalName=="Name"&&a.Value==name));
    }

    [Theory]
    [InlineData("SurfaceEditorWindow","SewBodyList")]
    [InlineData("RepetitionEditorWindow","SeedList")]
    [InlineData("SketchEditorWindow","CornerProfileList")]
    public void ANameInAListOfCheckBoxesIsATextOfItsOwn(string window,string list)
    {
        foreach(var element in InBothInterfaces(window,list))
        {
            var box=Assert.Single(element.Descendants(),e=>e.Name.LocalName=="CheckBox");
            Assert.Null(box.Attribute("Content"));
            Assert.Equal("{Binding Label}",(string?)Assert.Single(box.Elements(),e=>e.Name.LocalName=="TextBlock").Attribute("Text"));
        }
    }

    [Theory]
    [InlineData("VaultItemGrid")]
    [InlineData("VaultLockGrid")]
    public void TheNameKeepsItsRoomInTheVaultsTables(string grid)
    {
        foreach(var element in InBothInterfaces("PdmVaultWindow",grid))
        {
            var name=element.Descendants().First(e=>e.Name.LocalName.EndsWith("Column",StringComparison.Ordinal));
            Assert.Contains("LangKeys.Name}",(string?)name.Attribute("Header"));Assert.Equal("*",(string?)name.Attribute("Width"));
            Assert.True(double.Parse((string?)name.Attribute("MinWidth")??"0",CultureInfo.InvariantCulture)>=80,$"{element.Name.LocalName} {grid}: the name may shrink to nothing.");
        }
    }
}
