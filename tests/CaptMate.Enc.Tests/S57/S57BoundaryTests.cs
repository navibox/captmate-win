using System.Buffers.Binary;
using CaptMate.Core.S57;
namespace CaptMate.Enc.Tests.S57;
public sealed class S57BoundaryTests
{
 [Theory]
 [InlineData(0u)]
 [InlineData(uint.MaxValue)]
 public void DecodeVrid_RejectsInvalidOrBoundaryRecordIds(uint id)
 {
  var bytes=new byte[8]; bytes[0]=110; BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(1,4),id); BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(5,2),1); bytes[7]=1;
  if(id==0) Assert.Throws<InvalidDataException>(()=>SpatialRecordDecoder.DecodeVrid(bytes));
  else Assert.Equal(id,SpatialRecordDecoder.DecodeVrid(bytes).RecordId);
 }
 [Theory]
 [InlineData(0)]
 [InlineData(4)]
 public void DecodeVrid_RejectsUnknownUpdateInstructions(byte instruction)
 {
  var bytes=new byte[8]; bytes[0]=130; bytes[4]=1; bytes[7]=instruction;
  Assert.Throws<InvalidDataException>(()=>SpatialRecordDecoder.DecodeVrid(bytes));
 }
 [Fact] public void DecodeVrid_RejectsUnknownRecordName()
 {
  var bytes=new byte[8]; bytes[0]=100; bytes[4]=1; bytes[7]=1;
  Assert.Throws<InvalidDataException>(()=>SpatialRecordDecoder.DecodeVrid(bytes));
 }
 [Fact] public void FeatureSpatialReferences_RejectPartialEntry()
 { Assert.Throws<InvalidDataException>(()=>SpatialRecordDecoder.DecodeFeatureSpatialReferences(new byte[7])); }
 [Fact] public void ConnectedNodeReferences_RejectPartialEntry()
 { Assert.Throws<InvalidDataException>(()=>SpatialRecordDecoder.DecodeConnectedNodeReferences(new byte[8])); }
 [Fact] public void CoordinateDecoders_RejectNonPositiveMultipliers()
 {
  Assert.Throws<ArgumentOutOfRangeException>(()=>SpatialCoordinateDecoder.Decode2D([],0));
  Assert.Throws<ArgumentOutOfRangeException>(()=>SpatialCoordinateDecoder.Decode3D([],1,0));
 }
 [Fact] public void CoordinateDecoders_AcceptEmptyArrays()
 {
  Assert.Empty(SpatialCoordinateDecoder.Decode2D([],1));
  Assert.Empty(SpatialCoordinateDecoder.Decode3D([],1,1));
 }
 [Fact] public void CoordinateTransform_ClampsMercatorLatitude()
 {
  var north=CoordinateTransform.ToWebMercator(new GeoCoordinate(0,90));
  var south=CoordinateTransform.ToWebMercator(new GeoCoordinate(0,-90));
  Assert.True(double.IsFinite(north.Y)); Assert.True(double.IsFinite(south.Y));
  Assert.Equal(-north.Y,south.Y,5);
 }
}
