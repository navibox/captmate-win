using CaptMate.Core.S57;
namespace CaptMate.Enc.Tests.S57;
public sealed class GeometryPartsTests
{
 private static SpatialObject Node(uint id,double x,double y) =>
  new(new SpatialRecordIdentifier(110,id,1,1,SpatialRecordType.IsolatedNode),[new GeoCoordinate(x,y)],[]);
 [Fact]
 public void BuildGeometryParts_PreservesIndependentFeatureReferences()
 {
  var chart=new ChartDataset(); chart.AddSpatialObject(Node(1,1,1)); chart.AddSpatialObject(Node(2,2,2));
  var feature=new FeatureObject(new FeatureRecordIdentifier(100,1,1,1,1,1,1));
  feature.AddSpatialReferences([new FeatureSpatialReference(110,1,1,1,0),new FeatureSpatialReference(110,2,1,1,0)]);
  var parts=chart.BuildGeometryParts(feature);
  Assert.Equal(2,parts.Count); Assert.Single(parts[0]); Assert.Single(parts[1]);
  Assert.Equal(1,parts[0][0].Longitude); Assert.Equal(2,parts[1][0].Longitude);
 }
 [Fact]
 public void SearchAttributes_IsCaseInsensitiveAndIgnoresEmptyQuery()
 {
  var chart=new ChartDataset(); var feature=new FeatureObject(new FeatureRecordIdentifier(100,1,1,1,1,1,1));
  feature.AddAttributes([new S57Attribute(1,"LIGHTHOUSE","ATTF",ReadOnlyMemory<byte>.Empty)]);
  chart.AddFeature(feature);
  Assert.Single(chart.SearchAttributes("house")); Assert.Empty(chart.SearchAttributes(" "));
 }

 [Fact]
 public void BuildGeometryParts_PreservesFaceBoundaryReferenceOrder()
 {
  var chart=new ChartDataset();
  chart.AddSpatialObject(new SpatialObject(new SpatialRecordIdentifier(130,10,1,1,SpatialRecordType.Edge),
   [new GeoCoordinate(1,0),new GeoCoordinate(2,0)],[]));
  chart.AddSpatialObject(new SpatialObject(new SpatialRecordIdentifier(130,11,1,1,SpatialRecordType.Edge),
   [new GeoCoordinate(2,0),new GeoCoordinate(2,1)],[]));
  chart.AddSpatialObject(new SpatialObject(new SpatialRecordIdentifier(130,12,1,1,SpatialRecordType.Edge),
   [new GeoCoordinate(2,1),new GeoCoordinate(1,0)],[]));
  chart.AddSpatialObject(new SpatialObject(new SpatialRecordIdentifier(140,20,1,1,SpatialRecordType.Face),[],
   [new SpatialNodeReference(130,12,1,1,3,0),new SpatialNodeReference(130,10,1,1,3,0),new SpatialNodeReference(130,11,1,1,3,0)]));
  var feature=new FeatureObject(new FeatureRecordIdentifier(100,2,1,1,1,1,1));
  feature.AddSpatialReferences([new FeatureSpatialReference(140,20,1,1,0)]);
  var points=Assert.Single(chart.BuildGeometryParts(feature));
  Assert.Equal(new[]{2d,1d,1d,2d,2d,2d},points.Select(p=>p.Longitude));
  Assert.Equal(new[]{1d,0d,0d,0d,1d,1d},points.Select(p=>p.Latitude));
 }
\n}