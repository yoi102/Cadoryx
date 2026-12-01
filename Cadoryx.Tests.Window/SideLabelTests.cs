using Cadoryx.wpf.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>Panel names on the side button strips (2026-12-01).</summary>
public sealed class SideLabelTests
{
    [Theory]
    [InlineData("Model","Model",false)]
    [InlineData("Modeling parameters","Modeling parameters",false)]
    [InlineData("模型","模\n型",true)]
    [InlineData("AI 助手","AI\n助\n手",true)]
    [InlineData("モデリングパラメーター","モ\nデ\nリ\nン\nグ\nパ\nラ\nメ\n｜\nタ\n｜",true)]
    public void ChineseAndJapaneseStandUprightOthersTurn(string name,string shown,bool upright)
    {
        Assert.Equal(shown,SideLabel.Text(name));Assert.Equal(upright,SideLabel.Upright(name));
    }
}
