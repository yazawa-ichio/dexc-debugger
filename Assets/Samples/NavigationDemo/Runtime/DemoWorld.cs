using UnityEngine;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>The colliders the demo measures against: a walled field of boxes with a few places made to be awkward.</summary>
	public static class DemoWorld
	{
		public static readonly Bounds Bounds = new Bounds(new Vector3(0f, 6f, 0f), new Vector3(128f, 16f, 128f));

		/// <summary>Builds the world in the open scene and returns how many colliders it made.</summary>
		public static int Build()
		{
			var count = 0;
			count += Box("Ground", new Vector3(0f, -0.5f, 0f), new Vector3(128f, 1f, 128f), Quaternion.identity);
			count += Box("WallN", new Vector3(0f, 3f, 63.5f), new Vector3(128f, 6f, 1f), Quaternion.identity);
			count += Box("WallS", new Vector3(0f, 3f, -63.5f), new Vector3(128f, 6f, 1f), Quaternion.identity);
			count += Box("WallE", new Vector3(63.5f, 3f, 0f), new Vector3(1f, 6f, 128f), Quaternion.identity);
			count += Box("WallW", new Vector3(-63.5f, 3f, 0f), new Vector3(1f, 6f, 128f), Quaternion.identity);

			// A raised floor with a ramp up to it.
			count += Box("Platform", new Vector3(25f, 4f, -25f), new Vector3(20f, 0.5f, 20f), Quaternion.identity);
			count += Box("Ramp", new Vector3(25f, 2.05f, -41f), new Vector3(4f, 0.5f, 12.8f), Quaternion.Euler(-19.5f, 0f, 0f));

			// A pen whose only ways in are a gap of 0.4 and a gap of 1.5.
			count += Box("PenFrontA", new Vector3(-40.1f, 2f, 30f), new Vector3(9.8f, 4f, 1f), Quaternion.identity);
			count += Box("PenFrontB", new Vector3(-30.275f, 2f, 30f), new Vector3(9.05f, 4f, 1f), Quaternion.identity);
			count += Box("PenFrontC", new Vector3(-19.625f, 2f, 30f), new Vector3(9.25f, 4f, 1f), Quaternion.identity);
			count += Box("PenBack", new Vector3(-30f, 2f, 46f), new Vector3(31f, 4f, 1f), Quaternion.identity);
			count += Box("PenLeft", new Vector3(-45.5f, 2f, 38f), new Vector3(1f, 4f, 17f), Quaternion.identity);
			count += Box("PenRight", new Vector3(-14.5f, 2f, 38f), new Vector3(1f, 4f, 17f), Quaternion.identity);

			// The same cube twice: once as a box collider, once as a mesh collider that is not convex.
			count += Box("SolidCube", new Vector3(-30f, 3f, -45f), new Vector3(6f, 6f, 6f), Quaternion.identity);
			var hollow = new GameObject("HollowCube");
			hollow.transform.position = new Vector3(-30f, 3f, -30f);
			hollow.transform.localScale = new Vector3(6f, 6f, 6f);
			var mesh = CubeMesh();
			var meshCollider = hollow.AddComponent<MeshCollider>();
			meshCollider.sharedMesh = mesh;
			meshCollider.convex = false;
			count++;

			var trigger = new GameObject("Trigger");
			trigger.transform.position = new Vector3(0f, 2f, 40f);
			var triggerBox = trigger.AddComponent<BoxCollider>();
			triggerBox.size = new Vector3(10f, 4f, 10f);
			triggerBox.isTrigger = true;

			var data = new TerrainData();
			data.heightmapResolution = 129;
			data.size = new Vector3(32f, 5f, 32f);
			var heights = new float[129, 129];
			for (var z = 0; z < 129; z++)
			{
				for (var x = 0; x < 129; x++)
				{
					var u = x / 128f;
					var v = z / 128f;
					heights[z, x] = Mathf.Sin(u * Mathf.PI) * Mathf.Sin(v * Mathf.PI) * (0.6f + 0.4f * Mathf.Sin(u * 9f) * Mathf.Sin(v * 7f));
				}
			}

			data.SetHeights(0, 0, heights);
			var terrain = Terrain.CreateTerrainGameObject(data);
			terrain.name = "Terrain";
			terrain.transform.position = new Vector3(16f, 0f, 16f);
			count++;

			var random = new System.Random(1234);
			for (var i = 0; i < 250; i++)
			{
				var x = (float)(random.NextDouble() * 116.0 - 58.0);
				var z = (float)(random.NextDouble() * 116.0 - 58.0);
				var width = 1f + (float)random.NextDouble() * 3f;
				var depth = 1f + (float)random.NextDouble() * 3f;
				var height = 1f + (float)random.NextDouble() * 4f;
				if (IsReserved(x, z))
				{
					continue;
				}

				count += Box("Box" + i, new Vector3(x, height * 0.5f, z), new Vector3(width, height, depth), Quaternion.Euler(0f, (float)random.NextDouble() * 90f, 0f));
			}

			return count;
		}

		static Mesh CubeMesh()
		{
			var mesh = new Mesh();
			var vertices = new Vector3[8];
			for (var i = 0; i < 8; i++)
			{
				vertices[i] = new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f);
			}

			mesh.vertices = vertices;
			mesh.triangles = new[]
			{
				0, 2, 1, 1, 2, 3,
				4, 5, 6, 5, 7, 6,
				0, 1, 4, 1, 5, 4,
				2, 6, 3, 3, 6, 7,
				0, 4, 2, 2, 4, 6,
				1, 3, 5, 3, 7, 5,
			};
			mesh.RecalculateBounds();
			return mesh;
		}

		static bool IsReserved(float x, float z)
		{
			if (x > 10f && x < 40f && z > -50f && z < -10f)
			{
				return true;
			}

			if (x > -49f && x < -11f && z > 24f && z < 50f)
			{
				return true;
			}

			if (x > -36f && x < -24f && z > -51f && z < -24f)
			{
				return true;
			}

			if (x > 13f && x < 51f && z > 13f && z < 51f)
			{
				return true;
			}

			if (Mathf.Abs(x) > 50f && Mathf.Abs(z) > 50f)
			{
				return true;
			}

			return x > -6f && x < 6f && z > 34f && z < 46f;
		}

		static int Box(string name, Vector3 position, Vector3 scale, Quaternion rotation)
		{
			var box = new GameObject(name);
			box.AddComponent<BoxCollider>();
			box.transform.SetPositionAndRotation(position, rotation);
			box.transform.localScale = scale;
			return 1;
		}


		/// <summary>Adds what the near-range cases need, inside the pen: a pole, and two raised slabs with a gap between.</summary>
		public static void BuildExtras()
		{
			Box("Pole", new Vector3(-38f, 1f, 43f), new Vector3(0.3f, 2f, 0.3f), Quaternion.identity);
			Box("SlabA", new Vector3(-41f, 1.5f, 34f), new Vector3(4f, 0.5f, 3f), Quaternion.identity);
			Box("SlabB", new Vector3(-35f, 1.5f, 34f), new Vector3(4f, 0.5f, 3f), Quaternion.identity);
			Box("Crate", new Vector3(-20f, 0.5f, 43f), new Vector3(2f, 1f, 2f), Quaternion.identity);
		}

		/// <summary>Adds a wall with two wings, open towards the position, a little ahead of it. Nothing knows about it.</summary>
		public static void BuildTrap(Vector3 position, Vector3 heading)
		{
			var rotation = Quaternion.LookRotation(heading, Vector3.up);
			var centre = position + heading * 3f;
			var right = rotation * Vector3.right;
			Box("TrapWall", centre + Vector3.up * 1.5f, new Vector3(8f, 3f, 0.5f), rotation);
			Box("TrapWingA", centre + right * 4f - heading * 2f + Vector3.up * 1.5f, new Vector3(0.5f, 3f, 4f), rotation);
			Box("TrapWingB", centre - right * 4f - heading * 2f + Vector3.up * 1.5f, new Vector3(0.5f, 3f, 4f), rotation);
		}

		/// <summary>Takes away what <see cref="BuildTrap"/> added, if anything.</summary>
		public static void RemoveTrap()
		{
			foreach (var name in new[] { "TrapWall", "TrapWingA", "TrapWingB" })
			{
				var part = GameObject.Find(name);
				if (part != null)
				{
					Object.DestroyImmediate(part);
				}
			}
		}
	}
}
