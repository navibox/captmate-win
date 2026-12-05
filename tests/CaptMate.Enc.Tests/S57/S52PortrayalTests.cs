using CaptMate.Core.S57;
namespace CaptMate.Enc.Tests.S57;
public sealed class S52PortrayalTests
{
 [Theory]
 [InlineData(S52Portrayal.DepthArea,3,10)]
 [InlineData(S52Portrayal.LandArea,3,20)]
 [InlineData(S52Portrayal.Coastline,2,50)]
 [InlineData(S52Portrayal.Sounding,1,80)]
 public void KnownObjectClassesHaveStablePortrayal(ushort objectClass,byte primitive,int priority)
 { var style=S52Portrayal.Resolve(objectClass,primitive); Assert.Equal(priority,style.DisplayPriority); Assert.True(style.LineWidth>=0); }
 [Theory]
 [InlineData(S52ColorScheme.Dusk)]
 [InlineData(S52ColorScheme.Night)]
 public void NonDayPalettesDifferFromDayPalette(S52ColorScheme scheme)
 { Assert.NotEqual(S52Portrayal.Resolve(S52Portrayal.DepthArea,3).FillArgb,S52Portrayal.Resolve(S52Portrayal.DepthArea,3,scheme).FillArgb); }
 [Fact] public void UnknownClassesUsePrimitiveFallback()
 { Assert.True(S52Portrayal.Resolve(ushort.MaxValue,1).SymbolRadius>0); Assert.True(S52Portrayal.Resolve(ushort.MaxValue,2).LineWidth>0); }
}