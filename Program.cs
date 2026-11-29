using System.Globalization;
using System.Numerics;
using SkiaSharp;
using System.Text.Json;
using System.Collections;
using System.Collections.Concurrent;

int mapSize = ParsePositiveIntArg(args, 0, 2048, "mapSize");
const int mapNodeClusterDivisor = 8;
float scale = ParseFloatArg(args, 2, 20.0f, "scale");
const int mapBuffer = 2;
int mapWidth = mapSize + (mapBuffer * 2);
int mapHeight = mapSize + (mapBuffer * 2);
const float radiusAroundInitialPointForPossibleCoord = 0.6f;
float radiusAroundPositionForConnection = 0.5f * scale;
int mapNodeClusterSize = (mapSize + mapNodeClusterDivisor - 1) / mapNodeClusterDivisor;

Console.WriteLine($"mapSize: {mapSize}, mapNodeClusterDivisor: {mapNodeClusterDivisor}, scale: {scale}");

ConcurrentDictionary<Guid, Node>[,] mapNodeClusters = new ConcurrentDictionary<Guid, Node>[mapNodeClusterSize, mapNodeClusterSize];

for (int i = 0; i < mapNodeClusterSize; i++)
{
  for (int j = 0; j < mapNodeClusterSize; j++)
  {
    mapNodeClusters[i, j] = [];
  }
};

Console.WriteLine("Generating nodes");

Parallel.For(0, mapSize, x =>
{
  for (int y = 0; y < mapSize; y++)
  {
    float xModifier = GetNextRandomPositionModifier();
    float yModifier = GetNextRandomPositionModifier();
    var newNode = new Node(Guid.NewGuid(),
                           new Vector2(x + mapBuffer + xModifier,
                                       y + mapBuffer + yModifier) * scale,
                                       []);
    int firstDimension = x / mapNodeClusterDivisor;
    int secondDimension = y / mapNodeClusterDivisor;
    mapNodeClusters[firstDimension, secondDimension].TryAdd(newNode.Id, newNode);
  }
});

foreach (var cluster in mapNodeClusters)
{
  if (cluster.IsEmpty)
  {
    Console.WriteLine("Found an empty cluster");
  }
}

List<int> sizes = [];
var enumerator = mapNodeClusters.GetEnumerator();
while (enumerator.MoveNext())
{
  if (enumerator.Current is IDictionary cluster)
  {
    sizes.Add(cluster.Count);
  }
}

Console.WriteLine($"Cleaning up nodes, average cluster size: {sizes.Average()}");

CleanUpExtraNodes(mapNodeClusterSize, mapNodeClusters, radiusAroundPositionForConnection);

sizes.Clear();
enumerator.Reset();
while (enumerator.MoveNext())
{
  if (enumerator.Current is IDictionary cluster)
  {
    sizes.Add(cluster.Count);
  }
}

Console.WriteLine($"Finished cleaning up nodes, average cluster size is now: {sizes.Average()}");

Console.WriteLine("Building node relationships");

Parallel.For(0, mapNodeClusterSize, i =>
// for (int i = 0; i < mapNodeClusterSize; i++)
{
  for (int j = 0; j < mapNodeClusterSize; j++)
  {
    List<Node> relevantNodes = [.. mapNodeClusters[i, j].Values];

    AddRelevantNodeClusters(mapNodeClusterSize, mapNodeClusters, i, j, relevantNodes);

    foreach (var node in mapNodeClusters[i, j].Values)
    {
      List<Node> neighboringNodes = [];
      float radius = 0;
      do
      {
        radius += radiusAroundPositionForConnection;
        neighboringNodes = [.. relevantNodes.Where(n => n != node
                                               && !n.Nodes.Contains(node)
                                               && Vector2.Distance(n.Position, node.Position) < radius)];
      } while (neighboringNodes.Count < 2);

      node.Nodes.AddRange(neighboringNodes.Take(5));
    }
  }
});

sizes.Clear();
enumerator.Reset();
while (enumerator.MoveNext())
{
  if (enumerator.Current is IDictionary<Guid, Node> cluster)
  {
    sizes.AddRange(cluster.Select(c => c.Value.Nodes.Count));
  }
}

Console.WriteLine($"Average connection count {sizes.Average()}");

Console.WriteLine("Writing to JSON and SVG");

using var mapJsonFileStream = File.Create("map.json");
using var mapJsonStream = new Utf8JsonWriter(mapJsonFileStream);
mapJsonStream.WriteStartArray();
var bounds = new SKRect(0, 0, mapWidth * scale, mapHeight * scale);
using var svgStream = File.Create("map.svg");
using var canvas = SKSvgCanvas.Create(bounds, svgStream);

ApplySomethingToAllNodes(node =>
{
  foreach (var connected in node.Nodes)
  {
    float x1 = node.Position.X;
    float y1 = node.Position.Y;
    float x2 = connected.Position.X;
    float y2 = connected.Position.Y;
    canvas.DrawLine(x1, y1, x2, y2, new SKPaint { Color = SKColors.Blue, StrokeWidth = 1 });
  }

  mapJsonStream.WriteStartObject();
  mapJsonStream.WriteString("id", node.Id);
  mapJsonStream.WriteStartObject("position");
  mapJsonStream.WriteNumber("x", node.Position.X);
  mapJsonStream.WriteNumber("y", node.Position.Y);
  mapJsonStream.WriteEndObject();
  mapJsonStream.WriteStartArray("connectedNodes");
  foreach (var innerNode in node.Nodes)
  {
    mapJsonStream.WriteStringValue(innerNode.Id);
  }
  mapJsonStream.WriteEndArray();
  mapJsonStream.WriteEndObject();
});

ApplySomethingToAllNodes(node =>
{
  float x = node.Position.X;
  float y = node.Position.Y;
  canvas.DrawCircle(x, y, 3, new SKPaint { Color = SKColors.Black });
});

mapJsonStream.WriteEndArray();

void ApplySomethingToAllNodes(Action<Node> action)
{
  for (int i = 0; i < mapNodeClusterSize; i++)
  {
    for (int j = 0; j < mapNodeClusterSize; j++)
    {
      foreach (var node in mapNodeClusters[i, j].Values)
      {
        action(node);
      }
    }
  }
}

static float GetNextRandomPositionModifier()
{
  int sign = Random.Shared.GetItems([-1, 1], 1)[0];
  float modifier = Random.Shared.NextSingle() * radiusAroundInitialPointForPossibleCoord;
  return modifier * sign;
}

static void AddRelevantNodeClusters(int mapNodeClusterSize, ConcurrentDictionary<Guid, Node>[,] mapNodeClusters, int i, int j, List<Node> relevantNodes)
{
  // Left side of cluster
  if (i - 1 >= 0)
  {
    // Top left
    if (j - 1 >= 0)
    {
      relevantNodes.AddRange(mapNodeClusters[i - 1, j - 1].Values);
    }

    // Mid left
    relevantNodes.AddRange(mapNodeClusters[i - 1, j].Values);

    // Bottom left
    if (j + 1 < mapNodeClusterSize)
    {
      relevantNodes.AddRange(mapNodeClusters[i - 1, j + 1].Values);
    }
  }

  // Top mid
  if (j - 1 >= 0)
  {
    relevantNodes.AddRange(mapNodeClusters[i, j - 1].Values);
  }

  // Bottom mid
  if (j + 1 < mapNodeClusterSize)
  {
    relevantNodes.AddRange(mapNodeClusters[i, j + 1].Values);
  }

  // Right side of cluster
  if (i + 1 < mapNodeClusterSize)
  {
    // Top right
    if (j - 1 >= 0)
    {
      relevantNodes.AddRange(mapNodeClusters[i + 1, j - 1].Values);
    }

    // Mid right
    relevantNodes.AddRange(mapNodeClusters[i + 1, j].Values);

    // Bottom right
    if (j + 1 < mapNodeClusterSize)
    {
      relevantNodes.AddRange(mapNodeClusters[i + 1, j + 1].Values);
    }
  }
}

static void CleanUpExtraNodes(int mapNodeClusterSize, ConcurrentDictionary<Guid, Node>[,] mapNodeClusters, float radiusAroundPositionForConnection)
{
  Parallel.For(0, (mapNodeClusterSize + 1) / 2, i =>
  {
    i *= 2;
    for (int j = 0; j < mapNodeClusterSize; j++)
    {
      CleanUpCluster(mapNodeClusterSize, mapNodeClusters, i, j, radiusAroundPositionForConnection);
    }
  });

  Parallel.For(0, mapNodeClusterSize / 2, i =>
  {
    i = (i * 2) + 1;
    for (int j = 0; j < mapNodeClusterSize; j++)
    {
      CleanUpCluster(mapNodeClusterSize, mapNodeClusters, i, j, radiusAroundPositionForConnection);
    }
  });
}

static void CleanUpCluster(int mapNodeClusterSize, ConcurrentDictionary<Guid, Node>[,] mapNodeClusters, int i, int j, float radiusAroundPositionForConnection)
{
  // Console.WriteLine($"Removing redundant nodes at {i}:{j}");
  bool removed = false;
  var currentCluster = mapNodeClusters[i, j];
  do
  {
    removed = false;
    List<Node> relevantNodes = [.. currentCluster.Values];

    AddRelevantNodeClusters(mapNodeClusterSize, mapNodeClusters, i, j, relevantNodes);

    List<Node> processedNodes = [];
    List<Node> toRemove = [];
    foreach (var node in currentCluster.Values)
    {
      relevantNodes.RemoveAll(n => n == null);

      if (processedNodes.Contains(node))
      {
        continue;
      }

      List<Node> nearbyNodes = [.. relevantNodes.Where(n => n != node && Vector2.Distance(n.Position, node.Position) <= radiusAroundPositionForConnection)];
      if (nearbyNodes.Count != 0)
      {
        toRemove.Add(node);
        processedNodes.AddRange(nearbyNodes);
        removed = true;
      }
    }
    foreach (var nodeToRemove in toRemove)
    {
      currentCluster.Remove(nodeToRemove.Id, out var _);
    }
  } while (removed);
}

static int ParsePositiveIntArg(string[] args, int index, int defaultValue, string name)
{
  if (args.Length > index)
  {
    if (int.TryParse(args[index], out int value) && value > 0)
    {
      return value;
    }
    Console.WriteLine($"Invalid {name} '{args[index]}', using default of {defaultValue}");
  }
  return defaultValue;
}

static float ParseFloatArg(string[] args, int index, float defaultValue, string name)
{
  if (args.Length > index)
  {
    if (float.TryParse(args[index], NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
    {
      return value;
    }
    Console.WriteLine($"Invalid {name} '{args[index]}', using default of {defaultValue}");
  }
  return defaultValue;
}

record class Node(Guid Id, Vector2 Position, List<Node> Nodes);
