using System;
using System.Collections.Generic;

namespace GeoAPP.Services.Exchange;

/// <summary>Słownik atrybutów GeoAPP ↔ IFC / LandXML / CityJSON (subset).</summary>
public static class ExchangeAttributeMap
{
  public static readonly IReadOnlyDictionary<string, string> GeoAppToIfcPset = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
  {
      ["ObjectCode"] = "Pset_GeoAPP.ObjectCode",
      ["ParcelNumber"] = "Pset_GeoAPP.ParcelNumber",
      ["LayerName"] = "Pset_GeoAPP.Layer",
      ["CrsCode"] = "Pset_GeoAPP.Crs",
      ["HeightSystem"] = "Pset_GeoAPP.HeightSystem",
      ["SurveyPointCode"] = "Pset_GeoAPP.SurveyCode",
      ["LevelName"] = "Pset_GeoAPP.Level",
      ["SolidKind"] = "Pset_GeoAPP.SolidKind",
      ["RoomName"] = "Pset_GeoAPP.RoomName"
  };

  public static readonly IReadOnlyDictionary<string, string> IfcToGeoApp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
  {
      ["Pset_GeoAPP.ObjectCode"] = "ObjectCode",
      ["Pset_GeoAPP.ParcelNumber"] = "ParcelNumber",
      ["Pset_GeoAPP.Layer"] = "LayerName",
      ["Pset_GeoAPP.Crs"] = "CrsCode",
      ["Name"] = "Name",
      ["Description"] = "Description"
  };

  public static readonly IReadOnlyDictionary<string, string> LandXmlKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
  {
      ["CgPoint@name"] = "Number",
      ["CgPoint@code"] = "Code",
      ["Parcel@name"] = "ParcelNumber",
      ["Alignment@name"] = "AlignmentName"
  };

  public static readonly IReadOnlyDictionary<string, string> CityJsonKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
  {
      ["attributes.id"] = "BuildingId",
      ["attributes.height"] = "Height",
      ["attributes.class"] = "BuildingClass"
  };

  public static string MapIfcProperty(string ifcKey) =>
      IfcToGeoApp.TryGetValue(ifcKey, out string? geo) ? geo : ifcKey;

  public static string MapGeoAppToIfc(string geoKey) =>
      GeoAppToIfcPset.TryGetValue(geoKey, out string? ifc) ? ifc : "Pset_GeoAPP." + geoKey;
}