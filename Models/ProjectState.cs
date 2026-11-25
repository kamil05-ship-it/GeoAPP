using System;

namespace GeoAPP.Models;

public sealed record ProjectState(int CurrentModuleIndex, string Name, DateTime CreatedAt);
