using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace CodeGraphExtractor;

internal static class RoslynAssetKeyResolver
{
    internal static string? ResolveBundleName(IOperation? value, IReadOnlyDictionary<ISymbol, IOperation>? arguments = null, int remainingDepth = 8)
    {
        if (value is null || remainingDepth <= 0) return null;
        return value switch
        {
            IConversionOperation conversion => ResolveBundleName(conversion.Operand, arguments, remainingDepth - 1),
            IParameterReferenceOperation parameter when arguments?.TryGetValue(parameter.Parameter, out var argument) == true =>
                ResolveBundleName(argument, arguments, remainingDepth - 1),
            ILocalReferenceOperation local => ResolveBundleName(ReadStableLocalInitializer(local), arguments, remainingDepth - 1),
            IFieldReferenceOperation { Field.IsReadOnly: true } field => ResolveBundleName(ReadStableReadonlyInitializer(field), arguments, remainingDepth - 1),
            IPropertyReferenceOperation { Property.Name: "assetBundle" } property when property.Property.ContainingType.ToDisplayString() == "UnityEngine.AssetBundleCreateRequest"
                && property.Property.ContainingAssembly.Name == "UnityEngine.AssetBundleModule" => ResolveBundleName(property.Instance, arguments, remainingDepth - 1),
            IInvocationOperation invocation when invocation.TargetMethod.ContainingType.ToDisplayString() == "UnityEngine.AssetBundle"
                && invocation.TargetMethod.ContainingAssembly.Name == "UnityEngine.AssetBundleModule"
                && invocation.TargetMethod.Name is "LoadFromFile" or "LoadFromFileAsync" => ReadBundleFileName(invocation.Arguments.FirstOrDefault()?.Value, arguments),
            _ => null
        };
    }

    private static string? ReadBundleFileName(IOperation? value, IReadOnlyDictionary<ISymbol, IOperation>? arguments)
    {
        var path = ResolveString(value, arguments);
        if (path is null && value is IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } concatenation)
        {
            var suffix = ResolveString(concatenation.RightOperand, arguments);
            if (suffix?.Contains('/') == true || suffix?.Contains('\\') == true) path = suffix;
        }
        if (path is null && value is IInvocationOperation invocation && invocation.TargetMethod.ContainingType.ToDisplayString() == "System.IO.Path"
            && invocation.TargetMethod.Name == "Combine") path = ResolveString(invocation.Arguments.LastOrDefault()?.Value, arguments);
        return path is null ? null : Path.GetFileName(path.Replace('\\', '/'));
    }

    internal static string? ResolveKeyPattern(IOperation? value, IReadOnlyDictionary<ISymbol, IOperation>? arguments = null)
    {
        var (pattern, constrained) = BuildKeyPattern(value, arguments, 8);
        return constrained ? "^(?:" + pattern + ")$" : null;
    }

    private static (string Pattern, bool Constrained) BuildKeyPattern(IOperation? value,
        IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        if (value is null || remainingDepth <= 0) return (".*", false);
        if (ResolveString(value, arguments, remainingDepth) is { } literal)
            return (System.Text.RegularExpressions.Regex.Escape(literal), literal.Length > 0);
        return value switch
        {
            IConversionOperation conversion => BuildKeyPattern(conversion.Operand, arguments, remainingDepth - 1),
            IParameterReferenceOperation parameter when arguments?.TryGetValue(parameter.Parameter, out var argument) == true =>
                BuildKeyPattern(argument, arguments, remainingDepth - 1),
            IParameterReferenceOperation parameter => BuildParameterCallerPattern(parameter, remainingDepth - 1),
            ILocalReferenceOperation local => BuildKeyPattern(ReadStableLocalInitializer(local), arguments, remainingDepth - 1),
            IFieldReferenceOperation { Field.IsReadOnly: true } field =>
                BuildKeyPattern(ReadStableReadonlyInitializer(field), arguments, remainingDepth - 1),
            IInvocationOperation invocation => BuildInvocationPattern(invocation, arguments, remainingDepth - 1),
            IPropertyReferenceOperation property when property.Property.GetMethod is { } getter =>
                BuildKeyPattern(GetReturnedValue(getter, value.SemanticModel!.Compilation), arguments, remainingDepth - 1),
            IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } binary => JoinPatterns(
                [BuildTextPattern(binary.LeftOperand, arguments, remainingDepth - 1), BuildTextPattern(binary.RightOperand, arguments, remainingDepth - 1)], false),
            IConditionalOperation conditional => ReadConditionalPatterns(conditional, arguments, remainingDepth - 1),
            ISwitchExpressionOperation expression => JoinPatterns(expression.Arms.Select(arm => BuildKeyPattern(arm.Value, arguments, remainingDepth - 1)), true),
            IInterpolatedStringOperation interpolation => JoinPatterns(interpolation.Parts.Select(part => part switch
            {
                IInterpolatedStringTextOperation text => (System.Text.RegularExpressions.Regex.Escape(text.Text.ConstantValue.Value as string ?? ""),
                    text.Text.ConstantValue.Value is string { Length: > 0 }),
                IInterpolationOperation { Alignment: null, FormatString: null } expression => BuildTextPattern(expression.Expression, arguments, remainingDepth - 1),
                _ => (".*", false)
            }), false),
            _ => (".*", false)
        };
    }

    private static (string Pattern, bool Constrained) BuildInvocationPattern(IInvocationOperation invocation,
        IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        if (remainingDepth <= 0) return (".*", false);
        if (invocation.TargetMethod.ContainingType.SpecialType == SpecialType.System_String && invocation.TargetMethod.Name == "Format")
            return BuildFormatPattern(invocation, arguments, remainingDepth);
        if (invocation.TargetMethod.ContainingType.SpecialType != SpecialType.System_String
            || invocation.TargetMethod.Name is not ("Join" or "Concat"))
            return BuildKeyPattern(GetReturnedValue(invocation.TargetMethod, invocation.SemanticModel!.Compilation),
                BindInvocationArguments(invocation, arguments), remainingDepth);
        var values = invocation.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).Select(argument => argument.Value).ToArray();
        var separator = "";
        if (invocation.TargetMethod.Name == "Join")
        {
            if (values.Length != 2 || ResolveString(values[0], arguments, remainingDepth) is not { } knownSeparator) return (".*", false);
            separator = knownSeparator;
            values = values.Skip(1).ToArray();
        }
        var elements = new List<IOperation>();
        foreach (var value in values) elements.AddRange(ResolveKeyCollection(value, arguments, remainingDepth) ?? [value]);
        var parts = new List<(string Pattern, bool Constrained)>();
        foreach (var element in elements)
        {
            if (parts.Count > 0) parts.Add((System.Text.RegularExpressions.Regex.Escape(separator), separator.Length > 0));
            parts.Add(BuildTextPattern(element, arguments, remainingDepth));
        }
        return JoinPatterns(parts, false);
    }

    private static (string Pattern, bool Constrained) BuildParameterCallerPattern(IParameterReferenceOperation parameter, int remainingDepth)
    {
        if (remainingDepth <= 0 || parameter.Parameter.ContainingSymbol is not IMethodSymbol containingMethod
            || HasAdditionalWrites(parameter.Parameter, parameter.SemanticModel!)) return (".*", false);
        // Same-type callers provide candidate evidence; public methods may also receive values from elsewhere.
        var callers = containingMethod.ContainingType.DeclaringSyntaxReferences.SelectMany(reference => reference.GetSyntax()
            .DescendantNodes().OfType<InvocationExpressionSyntax>());
        var patterns = new List<(string Pattern, bool Constrained)>();
        foreach (var caller in callers)
        {
            var methodName = caller.Expression switch
            {
                MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
                SimpleNameSyntax name => name.Identifier.ValueText,
                _ => null
            };
            if (methodName != containingMethod.Name) continue;
            var model = FindSourceSemanticModel(parameter.SemanticModel!.Compilation, caller.SyntaxTree);
            if (model?.GetOperation(caller) is not IInvocationOperation invocation || invocation.TargetMethod.ReducedFrom is not null
                || !SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.OriginalDefinition, containingMethod.OriginalDefinition)) continue;
            var argument = invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == parameter.Parameter.Ordinal);
            patterns.Add(BuildKeyPattern(argument?.Value, null, remainingDepth));
        }
        return JoinPatterns(patterns, true);
    }

    private static (string Pattern, bool Constrained) BuildFormatPattern(IInvocationOperation invocation,
        IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        var formatArgument = invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "format");
        if (formatArgument is null || ResolveString(formatArgument.Value, arguments, remainingDepth) is not { } format) return (".*", false);
        System.Text.CompositeFormat parsedFormat;
        try { parsedFormat = System.Text.CompositeFormat.Parse(format); }
        catch (FormatException) { return (".*", false); }
        int? suppliedCount = 0;
        foreach (var argument in invocation.Arguments.Where(argument => argument.Parameter?.Ordinal > formatArgument.Parameter!.Ordinal))
        {
            if (argument.Parameter!.IsParams && argument.Value.Type is IArrayTypeSymbol)
            {
                var elements = ResolveKeyCollection(argument.Value, arguments, remainingDepth);
                if (elements is null) { suppliedCount = null; break; }
                suppliedCount += elements.Count;
            }
            else suppliedCount++;
        }
        if (suppliedCount < parsedFormat.MinimumArgumentCount) return (".*", false);
        var parts = new List<(string Pattern, bool Constrained)>();
        var literalStart = 0;
        foreach (System.Text.RegularExpressions.Match formatToken in System.Text.RegularExpressions.Regex.Matches(format,
            @"{{|}}|\{[0-9]+(?:,[ \t]*[+-]?[0-9]+)?(?::[^{}]*)?\}"))
        {
            var literal = format[literalStart..formatToken.Index];
            if (literal.Contains('{') || literal.Contains('}')) return (".*", false);
            parts.Add((System.Text.RegularExpressions.Regex.Escape(literal), literal.Length > 0));
            parts.Add(formatToken.Value is "{{" or "}}" ? (System.Text.RegularExpressions.Regex.Escape(formatToken.Value[..1]), true) : (".*", false));
            literalStart = formatToken.Index + formatToken.Length;
        }
        var suffix = format[literalStart..];
        if (suffix.Contains('{') || suffix.Contains('}')) return (".*", false);
        parts.Add((System.Text.RegularExpressions.Regex.Escape(suffix), suffix.Length > 0));
        return JoinPatterns(parts, false);
    }

    private static (string Pattern, bool Constrained) BuildTextPattern(IOperation value,
        IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        while (value is IConversionOperation conversion) value = conversion.Operand;
        return value.Type?.SpecialType == SpecialType.System_String ? BuildKeyPattern(value, arguments, remainingDepth) : (".*", false);
    }

    private static (string Pattern, bool Constrained) ReadConditionalPatterns(IConditionalOperation conditional,
        IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        if (conditional.Condition.ConstantValue is { HasValue: true, Value: bool condition })
            return BuildKeyPattern(condition ? conditional.WhenTrue : conditional.WhenFalse, arguments, remainingDepth);
        return JoinPatterns([BuildKeyPattern(conditional.WhenTrue, arguments, remainingDepth),
            BuildKeyPattern(conditional.WhenFalse, arguments, remainingDepth)], true);
    }

    private static (string Pattern, bool Constrained) JoinPatterns(IEnumerable<(string Pattern, bool Constrained)> values, bool alternatives)
    {
        var parts = values.ToArray();
        if (parts.Length == 0) return (".*", false);
        return alternatives ? ("(?:" + string.Join('|', parts.Select(part => part.Pattern)) + ")", parts.All(part => part.Constrained))
            : (string.Concat(parts.Select(part => part.Pattern)), parts.Any(part => part.Constrained));
    }

    internal static string? ResolveString(IOperation? value, IReadOnlyDictionary<ISymbol, IOperation>? arguments = null, int remainingDepth = 8)
    {
        if (value is null || remainingDepth == 0) return null;
        if (value.ConstantValue.HasValue) return value.ConstantValue.Value as string;
        return value switch
        {
            IConversionOperation conversion => ResolveString(conversion.Operand, arguments, remainingDepth - 1),
            IParameterReferenceOperation parameter when arguments?.TryGetValue(parameter.Parameter, out var argument) == true =>
                ResolveString(argument, arguments, remainingDepth - 1),
            ILocalReferenceOperation local => ResolveString(ReadStableLocalInitializer(local), arguments, remainingDepth - 1),
            IFieldReferenceOperation field when field.Field.IsStatic && field.Field.IsReadOnly =>
                ResolveString(ReadStableReadonlyInitializer(field), arguments, remainingDepth - 1),
            IInvocationOperation invocation => ResolveInvocationKey(invocation, arguments, remainingDepth - 1),
            IObjectCreationOperation { Arguments: [var guidArgument] } creation when
                IsAssetReferenceType(creation.Type) => ResolveString(guidArgument.Value, arguments, remainingDepth - 1),
            IObjectCreationOperation creation when creation.Type?.ToDisplayString() == "UnityEngine.AddressableAssets.AssetLabelReference"
                && creation.Type.ContainingAssembly.Name == "Unity.Addressables" => ResolveString(creation.Initializer?.Initializers
                    .OfType<ISimpleAssignmentOperation>().FirstOrDefault(assignment => assignment.Target is IPropertyReferenceOperation { Property.Name: "labelString" })?.Value,
                    arguments, remainingDepth - 1),
            IPropertyReferenceOperation { Property.Name: "RuntimeKey" or "labelString" } runtimeKey when IsAddressableKeyType(runtimeKey.Instance?.Type) =>
                ResolveString(runtimeKey.Instance, arguments, remainingDepth - 1),
            IPropertyReferenceOperation property when property.Property.GetMethod is { } getter =>
                ResolveString(GetReturnedValue(getter, value.SemanticModel!.Compilation), arguments, remainingDepth - 1),
            IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } binary =>
                ResolveString(binary.LeftOperand, arguments, remainingDepth - 1) is { } left
                    && ResolveString(binary.RightOperand, arguments, remainingDepth - 1) is { } right ? left + right : null,
            IInterpolatedStringOperation interpolation => ResolveInterpolatedString(interpolation, arguments, remainingDepth - 1),
            _ => null
        };
    }

    private static string? ResolveInvocationKey(IInvocationOperation invocation, IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        if (remainingDepth <= 0) return null;
        if (invocation.TargetMethod.ContainingType.SpecialType != SpecialType.System_String)
            return ResolveString(GetReturnedValue(invocation.TargetMethod, invocation.SemanticModel!.Compilation),
                BindInvocationArguments(invocation, arguments), remainingDepth);
        var orderedArguments = invocation.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).ToArray();
        if (invocation.TargetMethod.Name == "Format" && orderedArguments.Any(argument => argument.Parameter?.Name == "provider"
            && argument.Value.ConstantValue is not { HasValue: true, Value: null })) return null;
        var values = orderedArguments.Where(argument => argument.Parameter?.Name != "provider").Select(argument => argument.Value).ToArray();
        if (invocation.TargetMethod.Name == "Join" && values.Length == 2)
        {
            var separator = ResolveString(values[0], arguments, remainingDepth);
            var keys = ResolveStringArguments(values.Skip(1), arguments, remainingDepth);
            return separator is not null && keys is not null ? string.Join(separator, keys) : null;
        }
        if (invocation.TargetMethod.Name == "Concat")
        {
            var keys = ResolveStringArguments(values, arguments, remainingDepth);
            return keys is null ? null : string.Concat(keys);
        }
        if (invocation.TargetMethod.Name != "Format" || values.Length < 2) return null;
        var format = ResolveString(values[0], arguments, remainingDepth);
        var substitutions = ResolveStringArguments(values.Skip(1), arguments, remainingDepth);
        if (format is null || substitutions is null) return null;
        try { return string.Format(System.Globalization.CultureInfo.InvariantCulture, format, substitutions.Cast<object>().ToArray()); }
        catch (FormatException) { return null; }
    }

    private static string? ResolveInterpolatedString(IInterpolatedStringOperation interpolation,
        IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        var parts = new List<string>();
        foreach (var part in interpolation.Parts)
        {
            var value = part switch
            {
                IInterpolatedStringTextOperation text => text.Text.ConstantValue.Value as string,
                IInterpolationOperation { Alignment: null, FormatString: null } expression => ResolveTextValue(expression.Expression, arguments, remainingDepth),
                _ => null
            };
            if (value is null) return null;
            parts.Add(value);
        }
        return string.Concat(parts);
    }

    internal static IReadOnlyDictionary<ISymbol, IOperation> BindInvocationArguments(IInvocationOperation invocation,
        IReadOnlyDictionary<ISymbol, IOperation>? outerArguments = null)
    {
        var arguments = new Dictionary<ISymbol, IOperation>(SymbolEqualityComparer.Default);
        if (outerArguments is not null)
            foreach (var pair in outerArguments) arguments[pair.Key] = pair.Value;
        foreach (var argument in invocation.Arguments.Where(argument => argument.Parameter is not null))
            arguments[GetSourceDefinition(argument.Parameter!, invocation.SemanticModel!.Compilation)] = argument.Value;
        return arguments;
    }

    internal static IReadOnlyDictionary<ISymbol, ITypeSymbol> BindInvocationTypeArguments(IInvocationOperation invocation,
        IReadOnlyDictionary<ISymbol, ITypeSymbol>? outerTypes = null)
    {
        var types = new Dictionary<ISymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        if (outerTypes is not null)
            foreach (var pair in outerTypes) types[pair.Key] = pair.Value;
        var method = invocation.TargetMethod;
        for (var index = 0; index < method.TypeParameters.Length; index++)
        {
            var parameter = GetSourceDefinition(method.OriginalDefinition.TypeParameters[index], invocation.SemanticModel!.Compilation);
            var argument = method.TypeArguments[index];
            if (argument is ITypeParameterSymbol) argument = (ITypeSymbol)GetSourceDefinition(argument, invocation.SemanticModel!.Compilation);
            types[parameter] = outerTypes?.GetValueOrDefault(argument) ?? argument;
        }
        return types;
    }

    private static ISymbol GetSourceDefinition(ISymbol symbol, Compilation compilation)
    {
        symbol = symbol.OriginalDefinition;
        var declaration = symbol.DeclaringSyntaxReferences.FirstOrDefault();
        if (declaration is null) return symbol;
        return FindSourceSemanticModel(compilation, declaration.SyntaxTree)?.GetDeclaredSymbol(declaration.GetSyntax()) ?? symbol;
    }

    private static string[]? ResolveStringArguments(IEnumerable<IOperation> values,
        IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        var keys = new List<string>();
        foreach (var value in values)
        {
            var elements = ResolveKeyCollection(value, arguments, remainingDepth) ?? [value];
            foreach (var element in elements)
            {
                if (ResolveTextValue(element, arguments, remainingDepth) is not { } key) return null;
                keys.Add(key);
            }
        }
        return keys.ToArray();
    }

    private static string? ResolveTextValue(IOperation value, IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        while (value is IConversionOperation conversion) value = conversion.Operand;
        return value.Type?.SpecialType == SpecialType.System_String ? ResolveString(value, arguments, remainingDepth) : null;
    }

    private static IOperation? ReadStableLocalInitializer(ILocalReferenceOperation local)
    {
        var model = local.SemanticModel!;
        if (HasAdditionalWrites(local.Local, model)) return null;
        var initializer = GetInitializer(local.Local, model.Compilation);
        if ((IsAddressableKeyType(local.Local.Type) || IsAddressableKeyType(initializer?.Type))
            && HasMutableValueMutationOrEscape(local.Local, model)) return null;
        return initializer;
    }

    private static IOperation? ReadStableReadonlyInitializer(IFieldReferenceOperation field)
    {
        var model = field.SemanticModel!;
        if (HasAdditionalWrites(field.Field, model)) return null;
        var initializer = GetInitializer(field.Field, model.Compilation);
        if ((IsAddressableKeyType(field.Type) || IsAddressableKeyType(initializer?.Type))
            && (field.Field.DeclaredAccessibility != Accessibility.Private || HasMutableValueMutationOrEscape(field.Field, model))) return null;
        return initializer;
    }

    internal static IReadOnlyList<IOperation>? ResolveKeyCollection(IOperation? value,
        IReadOnlyDictionary<ISymbol, IOperation>? arguments = null, int remainingDepth = 8)
    {
        if (value is null || remainingDepth <= 0) return null;
        return value switch
        {
            IConversionOperation conversion => ResolveKeyCollection(conversion.Operand, arguments, remainingDepth - 1),
            IParameterReferenceOperation parameter when arguments?.TryGetValue(parameter.Parameter, out var argument) == true =>
                ResolveKeyCollection(argument, arguments, remainingDepth - 1),
            ILocalReferenceOperation local when !HasAdditionalWrites(local.Local, value.SemanticModel!)
                && !HasMutableValueMutationOrEscape(local.Local, value.SemanticModel!) =>
                ResolveKeyCollection(GetInitializer(local.Local, value.SemanticModel!.Compilation), arguments, remainingDepth - 1),
            IFieldReferenceOperation { Field.IsReadOnly: true, Field.DeclaredAccessibility: Accessibility.Private } field
                when !HasAdditionalWrites(field.Field, value.SemanticModel!) && !HasMutableValueMutationOrEscape(field.Field, value.SemanticModel!) =>
                ResolveKeyCollection(GetInitializer(field.Field, value.SemanticModel!.Compilation), arguments, remainingDepth - 1),
            IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
            ICollectionExpressionOperation collection when collection.Elements.All(element => element is not ISpreadOperation) => collection.Elements,
            IObjectCreationOperation creation when creation.Type?.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.List<T>" =>
                ResolveListElements(creation, arguments, remainingDepth - 1),
            IInvocationOperation invocation => ResolveKeyCollection(GetReturnedValue(invocation.TargetMethod, value.SemanticModel!.Compilation),
                BindInvocationArguments(invocation, arguments), remainingDepth - 1),
            _ => null
        };
    }

    private static IReadOnlyList<IOperation>? ResolveListElements(IObjectCreationOperation creation,
        IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        var elements = new List<IOperation>();
        if (creation.Arguments is [var constructorArgument])
        {
            if (constructorArgument.Parameter?.Type.SpecialType == SpecialType.System_Int32)
            {
                if (constructorArgument.Value.ConstantValue.Value is not int capacity || capacity < 0) return null;
            }
            else
            {
                var initialElements = ResolveKeyCollection(constructorArgument.Value, arguments, remainingDepth);
                if (initialElements is null) return null;
                elements.AddRange(initialElements);
            }
        }
        if (creation.Initializer is not { } initializer) return elements;
        foreach (var item in initializer.Initializers)
        {
            if (item is not IInvocationOperation { TargetMethod.Name: "Add", Arguments: [var argument] }) return null;
            elements.Add(argument.Value);
        }
        return elements;
    }

    private static bool HasMutableValueMutationOrEscape(ISymbol symbol, SemanticModel model)
    {
        var scopes = symbol is ILocalSymbol ? symbol.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax().Ancestors()
            .First(node => node is BaseMethodDeclarationSyntax or AnonymousFunctionExpressionSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax))
            : symbol.ContainingType.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax());
        foreach (var scope in scopes)
        {
            var scopeModel = FindSourceSemanticModel(model.Compilation, scope.SyntaxTree);
            if (scopeModel is null) return true;
            foreach (var identifier in scope.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (!SymbolEqualityComparer.Default.Equals(scopeModel.GetSymbolInfo(identifier).Symbol, symbol)) continue;
                SyntaxNode reference = identifier.Parent is MemberAccessExpressionSyntax member && member.Name == identifier ? member : identifier;
                var use = scopeModel.GetOperation(reference)?.Parent;
                while (use is IConversionOperation) use = use.Parent;
                if (use is IArgumentOperation { Parent: IInvocationOperation call } && call.TargetMethod.ContainingType.Name == "Addressables"
                    && call.TargetMethod.ContainingAssembly.Name == "Unity.Addressables"
                    && call.TargetMethod.Name is "LoadAssetAsync" or "LoadAssetsAsync" or "InstantiateAsync" or "LoadSceneAsync") continue;
                if (use is IInvocationOperation referenceCall && IsAddressableKeyType(referenceCall.TargetMethod.ContainingType)
                    && referenceCall.TargetMethod.Name is "LoadAssetAsync" or "InstantiateAsync" or "LoadSceneAsync") continue;
                if (use is IArgumentOperation { Parent: IInvocationOperation stringCall } && stringCall.TargetMethod.ContainingType.SpecialType == SpecialType.System_String
                    && stringCall.TargetMethod.Name is "Join" or "Concat" or "Format") continue;
                if (use is IArgumentOperation { Parent: IObjectCreationOperation creation }
                    && creation.Type?.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.List<T>") continue;
                if (use is IArrayElementReferenceOperation or IPropertyReferenceOperation { Property.Name: "Length" or "Count" or "RuntimeKey" or "labelString" }) continue;
                return true;
            }
        }
        return false;
    }

    internal static IOperation? GetReturnedValue(IMethodSymbol method, Compilation compilation)
    {
        if (method.DeclaringSyntaxReferences.Length != 1 || method.IsVirtual || method.IsOverride || method.IsAbstract) return null;
        var declaration = method.DeclaringSyntaxReferences[0].GetSyntax();
        var model = FindSourceSemanticModel(compilation, declaration.SyntaxTree);
        if (model is null) return null;
        var expression = declaration switch
        {
            MethodDeclarationSyntax { ExpressionBody: { } body } => body.Expression,
            MethodDeclarationSyntax { Body.Statements: [ReturnStatementSyntax statement] } => statement.Expression,
            AccessorDeclarationSyntax { ExpressionBody: { } body } => body.Expression,
            AccessorDeclarationSyntax { Body.Statements: [ReturnStatementSyntax statement] } => statement.Expression,
            PropertyDeclarationSyntax { ExpressionBody: { } body } => body.Expression,
            ArrowExpressionClauseSyntax body => body.Expression,
            _ => null
        };
        return expression is null ? null : model.GetOperation(expression);
    }

    internal static int? ResolveInteger(IOperation? value, IReadOnlyDictionary<ISymbol, IOperation>? arguments = null, int remainingDepth = 8)
    {
        if (value is null || remainingDepth <= 0) return null;
        if (value.ConstantValue is { HasValue: true, Value: int number }) return number;
        return value switch
        {
            IConversionOperation conversion => ResolveInteger(conversion.Operand, arguments, remainingDepth - 1),
            IParameterReferenceOperation parameter when arguments?.TryGetValue(parameter.Parameter, out var argument) == true =>
                ResolveInteger(argument, arguments, remainingDepth - 1),
            ILocalReferenceOperation local => ResolveInteger(ReadStableLocalInitializer(local), arguments, remainingDepth - 1),
            IFieldReferenceOperation { Field.IsReadOnly: true } field => ResolveInteger(ReadStableReadonlyInitializer(field), arguments, remainingDepth - 1),
            IPropertyReferenceOperation { Property.GetMethod: { } getter } =>
                ResolveInteger(GetReturnedValue(getter, value.SemanticModel!.Compilation), arguments, remainingDepth - 1),
            IInvocationOperation invocation => ResolveInteger(GetReturnedValue(invocation.TargetMethod, value.SemanticModel!.Compilation),
                BindInvocationArguments(invocation, arguments), remainingDepth - 1),
            _ => null
        };
    }

    private static IOperation? GetInitializer(ISymbol symbol, Compilation compilation)
    {
        var declaration = symbol.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax() as VariableDeclaratorSyntax;
        if (declaration?.Initializer is not { } initializer) return null;
        return FindSourceSemanticModel(compilation, declaration.SyntaxTree)?.GetOperation(initializer.Value);
    }

    private static SemanticModel? FindSourceSemanticModel(Compilation compilation, SyntaxTree sourceTree)
    {
        if (compilation.ContainsSyntaxTree(sourceTree)) return compilation.GetSemanticModel(sourceTree);
        var pending = new Stack<Compilation>(compilation.References.OfType<CompilationReference>().Select(reference => reference.Compilation));
        var visited = new HashSet<Compilation>();
        while (pending.TryPop(out var candidate))
        {
            if (!visited.Add(candidate)) continue;
            if (candidate.ContainsSyntaxTree(sourceTree)) return candidate.GetSemanticModel(sourceTree);
            foreach (var reference in candidate.References.OfType<CompilationReference>()) pending.Push(reference.Compilation);
        }
        return null;
    }

    private static bool HasAdditionalWrites(ISymbol symbol, SemanticModel model)
    {
        IEnumerable<SyntaxNode> scopes = symbol is ILocalSymbol
            ? [symbol.DeclaringSyntaxReferences[0].GetSyntax().Ancestors().First(node => node is BaseMethodDeclarationSyntax
                or AnonymousFunctionExpressionSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax)]
            : symbol.ContainingType.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax());
        foreach (var scope in scopes)
        {
            var scopeModel = FindSourceSemanticModel(model.Compilation, scope.SyntaxTree);
            if (scopeModel is null) return true;
            foreach (var identifier in scope.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (!SymbolEqualityComparer.Default.Equals(scopeModel.GetSymbolInfo(identifier).Symbol, symbol)) continue;
                if (identifier.Ancestors().OfType<AssignmentExpressionSyntax>().Any(assignment => assignment.Left.Span.Contains(identifier.Span))) return true;
                if (identifier.Ancestors().OfType<ArgumentSyntax>().Any(argument => argument.RefKindKeyword.RawKind != 0)) return true;
                if (identifier.Parent is PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax) return true;
            }
        }
        return false;
    }

    internal static CodeAssetFieldLookup? GetFieldLookup(IOperation? value, Func<ISymbol, string?> getCodeNodeId,
        IReadOnlyDictionary<ISymbol, IOperation>? arguments = null, int remainingDepth = 8)
    {
        if (value is null || remainingDepth <= 0) return null;
        while (value is IConversionOperation conversion) value = conversion.Operand;
        if (value is IParameterReferenceOperation parameter && arguments?.TryGetValue(parameter.Parameter, out var argument) == true)
            return GetFieldLookup(argument, getCodeNodeId, arguments, remainingDepth - 1);
        if (value is ILocalReferenceOperation local)
            return GetFieldLookup(ReadStableLocalInitializer(local), getCodeNodeId, arguments, remainingDepth - 1);
        if (value is IInvocationOperation invocation)
            return GetReturnedFieldLookup(invocation.TargetMethod, invocation.Instance, value.SemanticModel!.Compilation, getCodeNodeId,
                BindInvocationArguments(invocation, arguments), remainingDepth - 1);
        if (value is IPropertyReferenceOperation { Property.Name: "RuntimeKey" or "labelString" } property && IsAddressableKeyType(property.Instance?.Type))
            return GetFieldLookup(property.Instance, getCodeNodeId, arguments, remainingDepth - 1);
        if (value is IPropertyReferenceOperation getterProperty && getterProperty.Property.GetMethod is { } getter
            && !getterProperty.Property.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(field => SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, getterProperty.Property)))
            return GetReturnedFieldLookup(getter, getterProperty.Instance, value.SemanticModel!.Compilation, getCodeNodeId, arguments, remainingDepth - 1);
        var propertyParts = new Stack<string>();
        IFieldSymbol? rootField = null;
        while (value is not null)
        {
            if (value is IArrayElementReferenceOperation { Indices: [var index] } array
                && index.ConstantValue is { HasValue: true, Value: int elementIndex })
            {
                propertyParts.Push($"Array.data[{elementIndex}]");
                value = array.ArrayReference;
                continue;
            }
            if (value is IPropertyReferenceOperation { Property.IsIndexer: true, Arguments: [var indexArgument] } indexer
                && indexArgument.Value.ConstantValue is { HasValue: true, Value: int listIndex })
            {
                propertyParts.Push($"Array.data[{listIndex}]");
                value = indexer.Instance;
                continue;
            }
            if (value is IPropertyReferenceOperation autoProperty && autoProperty.Property.ContainingType.GetMembers().OfType<IFieldSymbol>()
                .FirstOrDefault(field => SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, autoProperty.Property)) is { } backingField)
            {
                if (HasAdditionalWrites(autoProperty.Property, autoProperty.SemanticModel!)) return null;
                propertyParts.Push(backingField.Name);
                rootField = backingField;
                value = autoProperty.Instance;
                continue;
            }
            if (value is IPropertyReferenceOperation)
            {
                var lookup = GetFieldLookup(value, getCodeNodeId, arguments, remainingDepth - 1);
                return lookup is null ? null : lookup with { PropertyPath = lookup.PropertyPath + "." + string.Join('.', propertyParts) };
            }
            if (value is not IFieldReferenceOperation field || field.Field.IsStatic) break;
            if (HasAdditionalWrites(field.Field, field.SemanticModel!)) return null;
            propertyParts.Push(field.Field.Name);
            rootField = field.Field;
            value = field.Instance;
        }
        return rootField is not null && value is IInstanceReferenceOperation && getCodeNodeId(rootField.ContainingType) is { } nodeId
            ? new CodeAssetFieldLookup(nodeId, string.Join('.', propertyParts)) : null;
    }

    private static CodeAssetFieldLookup? GetReturnedFieldLookup(IMethodSymbol method, IOperation? instance, Compilation compilation,
        Func<ISymbol, string?> getCodeNodeId, IReadOnlyDictionary<ISymbol, IOperation>? arguments, int remainingDepth)
    {
        var lookup = GetFieldLookup(GetReturnedValue(method, compilation), getCodeNodeId, arguments, remainingDepth);
        if (lookup is null || instance is null or IInstanceReferenceOperation) return lookup;
        var receiver = GetFieldLookup(instance, getCodeNodeId, arguments, remainingDepth);
        return receiver is null ? null : receiver with { PropertyPath = receiver.PropertyPath + "." + lookup.PropertyPath };
    }

    private static bool IsAssetReferenceType(ITypeSymbol? type)
    {
        for (var current = type as INamedTypeSymbol; current is not null; current = current.BaseType)
            if (current.ToDisplayString() == "UnityEngine.AddressableAssets.AssetReference" && current.ContainingAssembly.Name == "Unity.Addressables") return true;
        return false;
    }

    private static bool IsAddressableKeyType(ITypeSymbol? type) => IsAssetReferenceType(type)
        || type?.ToDisplayString() == "UnityEngine.AddressableAssets.AssetLabelReference" && type.ContainingAssembly.Name == "Unity.Addressables";
}
