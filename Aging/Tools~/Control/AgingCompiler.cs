using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Dexc.Aging.Analyzer;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Dexc.Aging.Control
{
	/// <summary>One file of the definitions as the compiler read it: the definition in it, its kind, and what it refers to.</summary>
	internal sealed class AgingUnit
	{
		/// <summary>The class name, which is the name of the definition.</summary>
		public string Name;

		/// <summary>The path relative to the folder of the definitions, with forward slashes.</summary>
		public string Path;

		/// <summary>Value, Scene, UIScene, Element, Operation, Boundary, Flow, ResolveFlow, Goal, Strategy, Parameter, Policy, Mission, Variable, Guidance, Restriction, or Shared.</summary>
		public string Kind;

		/// <summary>The property that holds the data of a declaration-only definition. Null for one that implements an interface.</summary>
		public string Member;

		/// <summary>The names of the definitions and shared classes its source names.</summary>
		public List<string> Dependencies = new List<string>();

		/// <summary>The definitions its constructor takes, in order.</summary>
		public List<string> Parameters = new List<string>();

		public string Type;
	}

	internal sealed class AgingBuild
	{
		public byte[] Assembly;
		public List<string> Errors = new List<string>();
		public List<AgingUnit> Units = new List<AgingUnit>();
		public string Entry;
		public bool Ok => Assembly != null;

		public AgingUnit Find(string name) => Units.FirstOrDefault(unit => unit.Name == name);

		/// <summary>The definition and everything it depends on, directly or not.</summary>
		public HashSet<string> Closure(string name)
		{
			var seen = new HashSet<string>();
			var open = new Stack<string>();
			open.Push(name);
			while (open.Count > 0)
			{
				var current = open.Pop();
				if (!seen.Add(current))
					continue;
				foreach (var dependency in Find(current)?.Dependencies ?? new List<string>())
					open.Push(dependency);
			}

			return seen;
		}

		/// <summary>
		/// The definitions a person approves: missions, policies, the fixed part of goals, restrictions, the boundaries and
		/// goals that judge a result, and all those depend on.
		/// </summary>
		public HashSet<string> Approved()
		{
			var approved = new HashSet<string>();
			foreach (var unit in Units)
			{
				switch (unit.Kind)
				{
					case "Mission":
					case "Policy":
						approved.Add(unit.Name);
						break;
					case "Goal":
					case "Boundary":
					case "Restriction":
						approved.UnionWith(Closure(unit.Name));
						break;
				}
			}

			return approved;
		}
	}

	/// <summary>
	/// Compiles definitions: checks them with the analyzer, works out the order they depend on each other in, writes the
	/// entry that makes each and adds it to the set, and emits the assembly the runner loads.
	/// </summary>
	internal static class AgingCompiler
	{
		private const string Library = "Dexc.Aging";

		private static readonly CSharpParseOptions s_ParseOptions = new CSharpParseOptions(LanguageVersion.CSharp9);
		private static readonly ImmutableArray<DiagnosticAnalyzer> s_Analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new AgingAnalyzer());

		// Debug, as for bots: the interpreter is told apart from optimized IL only by trouble.
		private static readonly CSharpCompilationOptions s_Options = new CSharpCompilationOptions(
			OutputKind.DynamicallyLinkedLibrary,
			optimizationLevel: OptimizationLevel.Debug,
			specificDiagnosticOptions: new Dictionary<string, ReportDiagnostic>
			{
				["CS1701"] = ReportDiagnostic.Suppress,
				["CS1702"] = ReportDiagnostic.Suppress,
			}
		);

		private static readonly Dictionary<string, string> s_Interfaces = new Dictionary<string, string>
		{
			["IAgingValue"] = "Value", ["IAgingScene"] = "Scene", ["IAgingElement"] = "Element", ["IAgingFlow"] = "Flow", ["IAgingGoal"] = "Goal",
		};

		private static readonly Dictionary<string, string> s_Data = new Dictionary<string, string>
		{
			["AgingUIScene"] = "UIScene", ["AgingOperation"] = "Operation", ["AgingBoundary"] = "Boundary", ["AgingResolveFlow"] = "ResolveFlow",
			["AgingStrategy"] = "Strategy", ["AgingParameter"] = "Parameter", ["AgingPolicy"] = "Policy", ["AgingMission"] = "Mission",
			["AgingVariable"] = "Variable", ["AgingGuidance"] = "Guidance", ["AgingRestriction"] = "Restriction",
		};

		/// <summary>The .cs files under the folders, by relative path. A file replaces the one at the same path in the folders before it.</summary>
		public static SortedDictionary<string, string> Sources(IEnumerable<string> folders)
		{
			var files = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (var folder in folders.Where(Directory.Exists))
			{
				var root = Path.GetFullPath(folder);
				foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
					files[path.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/')] = path;
			}

			return files;
		}

		/// <param name="sources">Relative path to full path.</param>
		/// <param name="responseFile">The references of the build, as ws refs wrote them.</param>
		public static AgingBuild Build(IDictionary<string, string> sources, string responseFile)
		{
			var references = File.ReadAllLines(responseFile)
				.Where(line => line.StartsWith("-r:", StringComparison.Ordinal))
				.Select(line => (MetadataReference)MetadataReference.CreateFromFile(line.Substring(3).Trim('"')))
				.ToList();
			var texts = sources.ToDictionary(pair => pair.Key, pair => File.ReadAllText(pair.Value));
			return Build(texts, references);
		}

		/// <param name="texts">Relative path to source text.</param>
		public static AgingBuild Build(IDictionary<string, string> texts, IReadOnlyList<MetadataReference> references)
		{
			var build = new AgingBuild();
			// The relative path is the file path, so that the analyzer sees the Shared folder and messages name the file as stored.
			var trees = texts.Select(pair => CSharpSyntaxTree.ParseText(pair.Value, s_ParseOptions, "/" + pair.Key, Encoding.UTF8)).ToList();
			var compilation = CSharpCompilation.Create("AgingDefinitions", trees, references, s_Options);
			AddErrors(build, compilation.GetDiagnostics());
			if (build.Errors.Count > 0)
				return build;
			AddErrors(build, compilation.WithAnalyzers(s_Analyzers).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult());
			if (build.Errors.Count > 0)
				return build;
			var context = Describe(build, compilation);
			if (build.Errors.Count > 0)
				return build;
			var order = Order(build);
			if (order == null)
				return build;
			build.Entry = Entry(order, context);
			compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(build.Entry, s_ParseOptions, "/AgingEntry.g.cs", Encoding.UTF8));
			using var image = new MemoryStream();
			var emitted = compilation.Emit(image);
			AddErrors(build, emitted.Diagnostics);
			if (emitted.Success && build.Errors.Count == 0)
				build.Assembly = image.ToArray();
			return build;
		}

		private static void AddErrors(AgingBuild build, IEnumerable<Diagnostic> diagnostics)
		{
			foreach (var diagnostic in diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
			{
				var span = diagnostic.Location.GetLineSpan();
				var file = diagnostic.Location.IsInSource ? span.Path.TrimStart('/') + "(" + (span.StartLinePosition.Line + 1) + "," + (span.StartLinePosition.Character + 1) + "): " : string.Empty;
				build.Errors.Add(file + "error " + diagnostic.Id + ": " + diagnostic.GetMessage());
			}
		}

		/// <summary>Reads each file's definition: its kind, where its data is, and what it refers to.</summary>
		/// <returns>The context type the definitions are written for, fully qualified.</returns>
		private static string Describe(AgingBuild build, CSharpCompilation compilation)
		{
			string context = null;
			var owner = new Dictionary<SyntaxTree, AgingUnit>();
			var types = new Dictionary<AgingUnit, INamedTypeSymbol>();
			foreach (var tree in compilation.SyntaxTrees)
			{
				var model = compilation.GetSemanticModel(tree);
				var declaration = tree.GetRoot().DescendantNodes(node => !(node is TypeDeclarationSyntax)).OfType<ClassDeclarationSyntax>().FirstOrDefault();
				if (declaration == null)
					continue;
				var type = model.GetDeclaredSymbol(declaration);
				var unit = new AgingUnit { Name = type.Name, Path = tree.FilePath.TrimStart('/'), Type = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) };
				ITypeSymbol holder = null;
				if (type.IsStatic)
					unit.Kind = "Shared";
				else if (type.Interfaces.Length == 1 && s_Interfaces.TryGetValue(type.Interfaces[0].Name, out var kind))
				{
					unit.Kind = kind;
					holder = type.Interfaces[0];
				}
				else
				{
					var property = type.GetMembers().OfType<IPropertySymbol>().First(candidate =>
						candidate.DeclaredAccessibility == Accessibility.Public && !candidate.IsStatic && candidate.Type.ContainingNamespace?.ToDisplayString() == Library);
					if (!s_Data.TryGetValue(property.Type.Name, out kind))
					{
						build.Errors.Add(unit.Path + ": error AGE008: " + property.Type.Name + " is not the data type of a kind of definition.");
						continue;
					}

					unit.Kind = kind;
					unit.Member = property.Name;
					holder = property.Type;
				}

				if (holder is INamedTypeSymbol named && named.TypeArguments.Length > 0)
				{
					var found = named.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
					if (context != null && context != found)
						build.Errors.Add(unit.Path + ": error AGE008: " + unit.Name + " is written for " + found + ", the others for " + context + ".");
					context = context ?? found;
				}

				if (build.Units.Any(other => other.Name == unit.Name))
					build.Errors.Add(unit.Path + ": error AGE008: Two definitions are named " + unit.Name + ".");
				build.Units.Add(unit);
				owner[tree] = unit;
				types[unit] = type;
			}

			foreach (var pair in types)
			{
				var unit = pair.Key;
				var constructor = pair.Value.InstanceConstructors.FirstOrDefault(candidate => candidate.DeclaredAccessibility == Accessibility.Public && !candidate.IsImplicitlyDeclared);
				foreach (var parameter in constructor?.Parameters ?? ImmutableArray<IParameterSymbol>.Empty)
				{
					var source = parameter.Type.DeclaringSyntaxReferences.FirstOrDefault();
					if (source == null || !owner.TryGetValue(source.SyntaxTree, out var other) || other.Kind == "Shared" || !SymbolEqualityComparer.Default.Equals(types[other], parameter.Type))
						build.Errors.Add(unit.Path + ": error AGE008: The constructor of " + unit.Name + " takes " + parameter.Type.Name + ", which is not a definition.");
					else
						unit.Parameters.Add(other.Name);
				}

				if (pair.Value.InstanceConstructors.Count(candidate => !candidate.IsImplicitlyDeclared) > 1)
					build.Errors.Add(unit.Path + ": error AGE008: " + unit.Name + " has more than one constructor.");
				var tree = pair.Value.DeclaringSyntaxReferences[0].SyntaxTree;
				var model = compilation.GetSemanticModel(tree);
				var seen = new HashSet<string>(unit.Parameters);
				foreach (var node in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
				{
					var symbol = model.GetSymbolInfo(node).Symbol;
					var named = symbol as INamedTypeSymbol ?? symbol?.ContainingType;
					while (named?.ContainingType != null)
						named = named.ContainingType;
					var source = named?.DeclaringSyntaxReferences.FirstOrDefault();
					if (source != null && source.SyntaxTree != tree && owner.TryGetValue(source.SyntaxTree, out var other))
						seen.Add(other.Name);
				}

				unit.Dependencies = seen.OrderBy(name => name, StringComparer.Ordinal).ToList();
			}

			if (context == null && build.Errors.Count == 0)
				build.Errors.Add("error AGE008: No definition names the context type. There must be at least one definition.");
			return context;
		}

		/// <summary>The definitions in an order in which each comes after those its constructor takes.</summary>
		private static List<AgingUnit> Order(AgingBuild build)
		{
			var order = new List<AgingUnit>();
			var state = new Dictionary<string, int>();
			bool Visit(AgingUnit unit)
			{
				state.TryGetValue(unit.Name, out var mark);
				if (mark == 2)
					return true;
				if (mark == 1)
				{
					build.Errors.Add(unit.Path + ": error AGE008: " + unit.Name + " takes itself through its constructor, directly or through others.");
					return false;
				}

				state[unit.Name] = 1;
				foreach (var parameter in unit.Parameters)
				{
					if (!Visit(build.Find(parameter)))
						return false;
				}

				state[unit.Name] = 2;
				order.Add(unit);
				return true;
			}

			foreach (var unit in build.Units.Where(unit => unit.Kind != "Shared").OrderBy(unit => unit.Name, StringComparer.Ordinal))
			{
				if (!Visit(unit))
					return null;
			}

			return order;
		}

		private static string Entry(List<AgingUnit> order, string context)
		{
			var text = new StringBuilder();
			text.Append("// <auto-generated/>\n");
			text.Append("public static class AgingEntry\n{\n");
			text.Append("\tpublic static void Declare(global::Dexc.Aging.AgingSet<").Append(context).Append("> set)\n\t{\n");
			var names = new Dictionary<string, string>();
			for (var index = 0; index < order.Count; index++)
				names[order[index].Name] = "d" + index;
			foreach (var unit in order)
			{
				var local = names[unit.Name];
				text.Append("\t\tvar ").Append(local).Append(" = new ").Append(unit.Type).Append('(');
				text.Append(string.Join(", ", unit.Parameters.Select(parameter => names[parameter])));
				text.Append(");\n");
				text.Append("\t\tset.Add(").Append(local).Append(unit.Member != null ? "." + unit.Member : string.Empty);
				text.Append(", \"").Append(unit.Name).Append("\", \"").Append(unit.Path).Append("\");\n");
			}

			text.Append("\t}\n}\n");
			return text.ToString();
		}
	}
}
