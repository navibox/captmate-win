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
 [Theory]
 [InlineData(S52ColorScheme.Day, 0xFFD5E8F0u)]
 [InlineData(S52ColorScheme.Dusk, 0xFF243642u)]
 [InlineData(S52ColorScheme.Night, 0xFF000B18u)]
 public void WaterBackgroundMatchesSelectedPalette(S52ColorScheme scheme, uint expected)
 { Assert.Equal(expected, S52Portrayal.GetBackgroundArgb(scheme)); }
 [Theory]
 [InlineData(S52Portrayal.Lights, S52SymbolShape.Star)]
 [InlineData(S52Portrayal.Wrecks, S52SymbolShape.Cross)]
 [InlineData(S52Portrayal.Sounding, S52SymbolShape.Circle)]
 public void PointFeaturesExposeDistinctMarkerShapes(ushort objectClass, S52SymbolShape expected)
 { Assert.Equal(expected, S52Portrayal.Resolve(objectClass, 1).SymbolShape); }
 [Theory]
 [InlineData(25000, true)]
 [InlineData(50000, true)]
 [InlineData(75000, false)]
 [InlineData(100000, false)]
 public void ScaminHidesFeaturesOnlyWhenDisplayIsFartherOut(long scale, bool expected)
 {
  var feature = new FeatureObject(new FeatureRecordIdentifier(100, 9, 1, 1, 75, 1, 1));
  feature.AddAttributes([new S57Attribute(S52Portrayal.MinimumDisplayScaleAttribute,
   "50000", "ATTF", ReadOnlyMemory<byte>.Empty)]);
  Assert.Equal(expected, S52Portrayal.IsVisibleAtScale(feature, scale));
 }

 [Fact]
 public void ScaminMissingMalformedOrDuplicateDoesNotHideFeature()
 {
  var missing = new FeatureObject(new FeatureRecordIdentifier(100, 10, 1, 1, 75, 1, 1));
  Assert.True(S52Portrayal.IsVisibleAtScale(missing, 100000));
  missing.AddAttributes([new S57Attribute(S52Portrayal.MinimumDisplayScaleAttribute,
   "bad", "ATTF", ReadOnlyMemory<byte>.Empty)]);
  Assert.True(S52Portrayal.IsVisibleAtScale(missing, 100000));
  missing.AddAttributes([new S57Attribute(S52Portrayal.MinimumDisplayScaleAttribute,
   "50000", "ATTF", ReadOnlyMemory<byte>.Empty)]);
  Assert.True(S52Portrayal.IsVisibleAtScale(missing, 100000));
 }

 [Fact]
 public void ScaminRejectsInvalidDisplayScale()
 {
  var feature = new FeatureObject(new FeatureRecordIdentifier(100, 11, 1, 1, 75, 1, 1));
  Assert.Throws<ArgumentOutOfRangeException>(() => S52Portrayal.IsVisibleAtScale(feature, 0));
 }

 [Fact]
 public void DisplayScaleCalculatorUsesPhysicalDipSizeAtEquator()
 {
  var scale = S52DisplayScaleCalculator.CalculateDisplayScaleDenominator(1, 0);
  Assert.InRange(scale, 3778, 3781);
 }

 [Fact]
 public void DisplayScaleCalculatorCorrectsForWebMercatorLatitude()
 {
  var equator = S52DisplayScaleCalculator.CalculateDisplayScaleDenominator(1, 0);
  var latitude60 = S52DisplayScaleCalculator.CalculateDisplayScaleDenominator(1, 60);
  Assert.InRange(latitude60, equator / 2 - 1, equator / 2 + 1);
 }

 [Fact]
 public void DisplayScaleCalculatorRespondsToZoomScale()
 {
  var zoomedOut = S52DisplayScaleCalculator.CalculateDisplayScaleDenominator(2, 0);
  var zoomedIn = S52DisplayScaleCalculator.CalculateDisplayScaleDenominator(0.5, 0);
  Assert.InRange(zoomedIn, zoomedOut / 4 - 1, zoomedOut / 4 + 1);
 }

 [Theory]
 [InlineData(0, 0)]
 [InlineData(double.NaN, 0)]
 [InlineData(1, 90)]
 public void DisplayScaleCalculatorRejectsInvalidViewport(double metresPerDip, double latitude)
 {
  Assert.Throws<ArgumentOutOfRangeException>(() =>
   S52DisplayScaleCalculator.CalculateDisplayScaleDenominator(metresPerDip, latitude));
 }

 [Fact] public void UnknownClassesUsePrimitiveFallback()
 { Assert.True(S52Portrayal.Resolve(ushort.MaxValue,1).SymbolRadius>0); Assert.True(S52Portrayal.Resolve(ushort.MaxValue,2).LineWidth>0); }
}