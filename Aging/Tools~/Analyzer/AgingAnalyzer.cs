using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Dexc.Aging.Analyzer
{
	/// <summary>
	/// Turns what a definition must not do into compile errors: change the game, touch an input device, keep running,
	/// reach files or the network, reflect, keep a value outside a call, or hand a delegate to compiled code. Each message
	/// says what to write instead, because its reader is a coding agent that will act on it.
	///
	/// It cannot see through a method of the game that changes the game. The runner watches for that while it plays.
	/// </summary>
	[DiagnosticAnalyzer(LanguageNames.CSharp)]
	public sealed class AgingAnalyzer : DiagnosticAnalyzer
	{
		private const string Library = "Dexc.Aging";

		private static DiagnosticDescriptor Rule(string id, string message) =>
			new DiagnosticDescriptor(id, id, message, "DexcAging", DiagnosticSeverity.Error, true);

		private static readonly DiagnosticDescriptor Write = Rule(
			"AGE001",
			"A definition only reads the game: {0} is written here. Assign only to locals. To keep a value between calls, use a variable definition through context.Flow, context.Goal or context.Global."
		);
		private static readonly DiagnosticDescriptor Device = Rule(
			"AGE002",
			"A definition does not touch an input device: {0}. Declare the input with AgingInput in an operation; the runner gives it. GamepadButton is the only Input System type to name."
		);
		private static readonly DiagnosticDescriptor Running = Rule(
			"AGE003",
			"A definition does not wait or keep running: {0}. Return at once; the runner calls again each tick. To wait, pick AgingAction.Wait with a condition."
		);
		private static readonly DiagnosticDescriptor Outside = Rule(
			"AGE004",
			"A definition does not reach files or the network: {0}."
		);
		private static readonly DiagnosticDescriptor Reflection = Rule(
			"AGE005",
			"A definition does not use reflection: {0}. Name the member of the game directly; private members are open to definitions."
		);
		private static readonly DiagnosticDescriptor State = Rule(
			"AGE006",
			"A definition keeps no value of its own: {0}. Fields hold only the definitions the constructor received and its own declaration, read-only."
		);
		private static readonly DiagnosticDescriptor Delegates = Rule(
			"AGE007",
			"A definition makes no delegate: {0}. The VM cannot hand one to compiled code. Write a loop in place of LINQ, and a class that implements IAgingCondition in place of a lambda."
		);
		private static readonly DiagnosticDescriptor Shape = Rule(
			"AGE008",
			"{0}"
		);

		public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
			ImmutableArray.Create(Write, Device, Running, Outside, Reflection, State, Delegates, Shape);

		public override void Initialize(AnalysisContext context)
		{
			context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
			context.EnableConcurrentExecution();
			context.RegisterSyntaxNodeAction(
				CheckWrite,
				SyntaxKind.SimpleAssignmentExpression, SyntaxKind.AddAssignmentExpression, SyntaxKind.SubtractAssignmentExpression,
				SyntaxKind.MultiplyAssignmentExpression, SyntaxKind.DivideAssignmentExpression, SyntaxKind.ModuloAssignmentExpression,
				SyntaxKind.AndAssignmentExpression, SyntaxKind.OrAssignmentExpression, SyntaxKind.ExclusiveOrAssignmentExpression,
				SyntaxKind.LeftShiftAssignmentExpression, SyntaxKind.RightShiftAssignmentExpression, SyntaxKind.CoalesceAssignmentExpression,
				SyntaxKind.PreIncrementExpression, SyntaxKind.PreDecrementExpression, SyntaxKind.PostIncrementExpression, SyntaxKind.PostDecrementExpression
			);
			context.RegisterSyntaxNodeAction(CheckArgument, SyntaxKind.Argument);
			context.RegisterSyntaxNodeAction(CheckName, SyntaxKind.IdentifierName, SyntaxKind.GenericName);
			context.RegisterSyntaxNodeAction(
				node => Report(node, Running, "await"), SyntaxKind.AwaitExpression
			);
			context.RegisterSyntaxNodeAction(
				node => Report(node, Running, "yield"), SyntaxKind.YieldReturnStatement, SyntaxKind.YieldBreakStatement
			);
			context.RegisterSyntaxNodeAction(node => Report(node, Reflection, "typeof"), SyntaxKind.TypeOfExpression);
			context.RegisterSyntaxNodeAction(
				node => Report(node, Delegates, "a lambda"),
				SyntaxKind.SimpleLambdaExpression, SyntaxKind.ParenthesizedLambdaExpression, SyntaxKind.AnonymousMethodExpression
			);
			context.RegisterSyntaxNodeAction(node => Report(node, Delegates, "a query expression"), SyntaxKind.QueryExpression);
			context.RegisterSyntaxNodeAction(CheckMethodGroup, SyntaxKind.IdentifierName, SyntaxKind.SimpleMemberAccessExpression);
			context.RegisterSyntaxNodeAction(CheckInvocation, SyntaxKind.InvocationExpression);
			context.RegisterSyntaxNodeAction(CheckConstructor, SyntaxKind.ConstructorDeclaration);
			context.RegisterSymbolAction(CheckField, SymbolKind.Field);
			context.RegisterSymbolAction(CheckProperty, SymbolKind.Property);
			context.RegisterSymbolAction(CheckMethod, SymbolKind.Method);
			context.RegisterSymbolAction(CheckType, SymbolKind.NamedType);
			context.RegisterSyntaxTreeAction(CheckFile);
		}

		private static void Report(SyntaxNodeAnalysisContext context, DiagnosticDescriptor rule, string what) =>
			context.ReportDiagnostic(Diagnostic.Create(rule, context.Node.GetLocation(), what));

		private static void CheckWrite(SyntaxNodeAnalysisContext context)
		{
			ExpressionSyntax target;
			switch (context.Node)
			{
				case AssignmentExpressionSyntax assignment:
					target = assignment.Left;
					break;
				case PrefixUnaryExpressionSyntax prefix:
					target = prefix.Operand;
					break;
				default:
					target = ((PostfixUnaryExpressionSyntax)context.Node).Operand;
					break;
			}

			if (IsWritable(context, target))
				return;
			context.ReportDiagnostic(Diagnostic.Create(Write, target.GetLocation(), target.ToString()));
		}

		private static bool IsWritable(SyntaxNodeAnalysisContext context, ExpressionSyntax target)
		{
			while (target is ElementAccessExpressionSyntax element)
				target = element.Expression;
			if (target is DeclarationExpressionSyntax || target is TupleExpressionSyntax)
				return true;
			var symbol = context.SemanticModel.GetSymbolInfo(target, context.CancellationToken).Symbol;
			if (symbol == null || symbol.Kind == SymbolKind.Local || symbol.Kind == SymbolKind.Parameter || symbol.Kind == SymbolKind.Discard)
				return true;
			// The inputs of a command of the debug menu, made in the row of a shortcut.
			if (target.Parent is AssignmentExpressionSyntax && target.Parent.Parent is InitializerExpressionSyntax initializer
				&& initializer.Parent is ObjectCreationExpressionSyntax creation && IsCommand(context.SemanticModel.GetTypeInfo(creation, context.CancellationToken).Type))
				return true;
			// Its own read-only members, in its constructor.
			var constructor = target.FirstAncestorOrSelf<ConstructorDeclarationSyntax>();
			if (constructor == null || !(target is IdentifierNameSyntax || IsThisAccess(target)))
				return false;
			var owner = context.SemanticModel.GetDeclaredSymbol(constructor, context.CancellationToken)?.ContainingType;
			return SymbolEqualityComparer.Default.Equals(symbol.ContainingType, owner);
		}

		private static bool IsThisAccess(ExpressionSyntax target) =>
			target is MemberAccessExpressionSyntax access && access.Expression is ThisExpressionSyntax;

		private static bool IsCommand(ITypeSymbol type)
		{
			for (var current = type; current != null; current = current.BaseType)
			{
				var name = current.Name;
				if ((name == "DebugCommand" || name == "AsyncDebugCommand") && current.ContainingNamespace?.ToDisplayString() == "Dexc")
					return true;
			}

			return false;
		}

		private static void CheckArgument(SyntaxNodeAnalysisContext context)
		{
			var argument = (ArgumentSyntax)context.Node;
			if (argument.RefKindKeyword.IsKind(SyntaxKind.None) || argument.RefKindKeyword.IsKind(SyntaxKind.InKeyword))
				return;
			if (argument.Expression is DeclarationExpressionSyntax)
				return;
			var symbol = context.SemanticModel.GetSymbolInfo(argument.Expression, context.CancellationToken).Symbol;
			if (symbol == null || symbol.Kind == SymbolKind.Local || symbol.Kind == SymbolKind.Parameter || symbol.Kind == SymbolKind.Discard)
				return;
			context.ReportDiagnostic(Diagnostic.Create(Write, argument.GetLocation(), argument.Expression + " passed by " + argument.RefKindKeyword.Text));
		}

		private static void CheckName(SyntaxNodeAnalysisContext context)
		{
			var symbol = context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken).Symbol;
			if (symbol == null)
				return;
			var type = symbol as ITypeSymbol ?? symbol.ContainingType;
			if (type == null)
				return;
			if (type.TypeKind == TypeKind.Dynamic)
			{
				Report(context, Reflection, "dynamic");
				return;
			}

			var space = type.ContainingNamespace?.ToDisplayString() ?? string.Empty;
			var full = space + "." + type.Name;
			if (Under(space, "UnityEngine.InputSystem") && type.Name != "GamepadButton" || full == "UnityEngine.Input")
				Report(context, Device, full);
			else if (Under(space, "System.Threading") || Under(space, "System.Timers"))
				Report(context, Running, full);
			else if (Under(space, "System.IO") || Under(space, "System.Net"))
				Report(context, Outside, full);
			else if (Under(space, "System.Reflection"))
				Report(context, Reflection, full);
			else if (Under(space, "System.Linq"))
				Report(context, Delegates, full);
		}

		private static bool Under(string space, string root) =>
			space == root || space.StartsWith(root + ".", StringComparison.Ordinal);

		private static void CheckMethodGroup(SyntaxNodeAnalysisContext context)
		{
			var node = (ExpressionSyntax)context.Node;
			if (node.Parent is InvocationExpressionSyntax || node.Parent is MemberAccessExpressionSyntax parent && parent.Name == node)
				return;
			if (context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol is IMethodSymbol
				&& context.SemanticModel.GetTypeInfo(node, context.CancellationToken).ConvertedType?.TypeKind == TypeKind.Delegate)
				Report(context, Delegates, "the method group " + node);
		}

		private static void CheckInvocation(SyntaxNodeAnalysisContext context)
		{
			var invocation = (InvocationExpressionSyntax)context.Node;
			if (!(context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is IMethodSymbol method))
				return;
			if (method.Name == "GetType" && method.Parameters.Length == 0 && method.ContainingType.SpecialType == SpecialType.System_Object)
				Report(context, Reflection, "GetType");
		}

		private static void CheckConstructor(SyntaxNodeAnalysisContext context)
		{
			var constructor = (ConstructorDeclarationSyntax)context.Node;
			if (constructor.Body == null)
				return;
			foreach (var statement in constructor.Body.Statements)
			{
				if (statement is ExpressionStatementSyntax expression && expression.Expression is AssignmentExpressionSyntax)
					continue;
				context.ReportDiagnostic(Diagnostic.Create(State, statement.GetLocation(), "a constructor only assigns its fields"));
			}
		}

		private static void CheckField(SymbolAnalysisContext context)
		{
			var field = (IFieldSymbol)context.Symbol;
			if (field.IsImplicitlyDeclared || field.IsConst || field.ContainingType.TypeKind == TypeKind.Enum)
				return;
			if (field.IsStatic)
				context.ReportDiagnostic(Diagnostic.Create(State, field.Locations[0], "the static field " + field.Name));
			else if (!field.IsReadOnly)
				context.ReportDiagnostic(Diagnostic.Create(State, field.Locations[0], "the field " + field.Name + " is not readonly"));
			else if (!IsDeclaration(field.Type))
				context.ReportDiagnostic(Diagnostic.Create(State, field.Locations[0], "the field " + field.Name + " holds " + field.Type.ToDisplayString()));
		}

		private static void CheckProperty(SymbolAnalysisContext context)
		{
			var property = (IPropertySymbol)context.Symbol;
			if (property.SetMethod != null)
				context.ReportDiagnostic(Diagnostic.Create(State, property.Locations[0], "the property " + property.Name + " can be set"));
			else if (property.IsStatic && !property.ContainingType.IsStatic)
				context.ReportDiagnostic(Diagnostic.Create(State, property.Locations[0], "the static property " + property.Name));
		}

		private static void CheckMethod(SymbolAnalysisContext context)
		{
			var method = (IMethodSymbol)context.Symbol;
			if (method.IsAsync)
				context.ReportDiagnostic(Diagnostic.Create(Running, method.Locations[0], "the async method " + method.Name));
		}

		/// <summary>A definition class, or a type of the library such as a boundary, a scene of the UI or a rule.</summary>
		private static bool IsDeclaration(ITypeSymbol type)
		{
			if (type is IArrayTypeSymbol array)
				return IsDeclaration(array.ElementType);
			if (type.ContainingNamespace?.ToDisplayString() == Library)
				return true;
			return type.Locations.Any(location => location.IsInSource) && type.TypeKind == TypeKind.Class && !type.IsStatic;
		}

		private static void CheckType(SymbolAnalysisContext context)
		{
			var type = (INamedTypeSymbol)context.Symbol;
			if (type.TypeKind != TypeKind.Class)
			{
				context.ReportDiagnostic(Diagnostic.Create(Shape, type.Locations[0], "Only classes are declared in definitions: " + type.Name + "."));
				return;
			}

			if (type.IsStatic)
				return;
			if (type.BaseType != null && type.BaseType.SpecialType != SpecialType.System_Object)
				context.ReportDiagnostic(Diagnostic.Create(Shape, type.Locations[0], type.Name + " has a base class. The VM cannot call a class that has one through an interface."));
			var kinds = type.Interfaces.Count(candidate => candidate.ContainingNamespace?.ToDisplayString() == Library);
			if (type.Interfaces.Length > 1 || type.Interfaces.Length != kinds)
				context.ReportDiagnostic(Diagnostic.Create(Shape, type.Locations[0], type.Name + " implements more than the one interface of its kind. The VM gives a class one."));
			if (type.ContainingType != null)
			{
				if (kinds != 1 || type.Interfaces[0].Name != "IAgingCondition")
					context.ReportDiagnostic(Diagnostic.Create(Shape, type.Locations[0], "The nested class " + type.Name + " is not a condition. Only classes that implement IAgingCondition are nested."));
				return;
			}

			if (!type.IsSealed || type.DeclaredAccessibility != Accessibility.Public)
				context.ReportDiagnostic(Diagnostic.Create(Shape, type.Locations[0], "The definition " + type.Name + " must be public sealed."));
			if (kinds == 1 && type.Interfaces[0].Name == "IAgingCondition")
				context.ReportDiagnostic(Diagnostic.Create(Shape, type.Locations[0], "The condition " + type.Name + " is not a definition by itself. Nest it in the definition that uses it, or define a bool state value."));
			else if (kinds == 0 && DeclarationProperties(type) != 1)
				context.ReportDiagnostic(Diagnostic.Create(Shape, type.Locations[0], type.Name + " is not a definition. Implement the interface of a kind, or expose exactly one public property of a data type of Dexc.Aging."));
		}

		/// <summary>The public properties whose type is a data type of the library, which is how a declaration-only definition shows itself.</summary>
		public static int DeclarationProperties(INamedTypeSymbol type) =>
			type.GetMembers().OfType<IPropertySymbol>().Count(property =>
				property.DeclaredAccessibility == Accessibility.Public && !property.IsStatic && property.Type.ContainingNamespace?.ToDisplayString() == Library);

		private static void CheckFile(SyntaxTreeAnalysisContext context)
		{
			var root = context.Tree.GetRoot(context.CancellationToken);
			var types = root.DescendantNodes(node => !(node is TypeDeclarationSyntax)).OfType<BaseTypeDeclarationSyntax>().ToList();
			var path = context.Tree.FilePath.Replace('\\', '/');
			var shared = path.Contains("/Shared/");
			var statics = types.OfType<ClassDeclarationSyntax>().Count(type => type.Modifiers.Any(SyntaxKind.StaticKeyword));
			if (shared)
			{
				if (statics != types.Count)
					context.ReportDiagnostic(Diagnostic.Create(Shape, root.GetLocation(), "A file under Shared holds only static classes."));
				return;
			}

			if (statics > 0)
				context.ReportDiagnostic(Diagnostic.Create(Shape, root.GetLocation(), "A static class goes under the Shared folder."));
			else if (types.Count != 1)
				context.ReportDiagnostic(Diagnostic.Create(Shape, root.GetLocation(), "A file holds exactly one definition. This one declares " + types.Count + " top-level types."));
		}
	}
}
