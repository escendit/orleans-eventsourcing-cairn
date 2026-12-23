// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Snapshots;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

/// <summary>
/// Hashes a state's JSON contract, so a snapshot written in another shape of the state is never read.
/// </summary>
/// <remarks>
/// <para>
/// The contract is described from the source-generated metadata of the state and every type it reaches: each
/// property's JSON name, whether it's required or nullable, and its type; the element, key, and value types of
/// collections; and polymorphic types with their discriminators. Properties and derived types are sorted, so the
/// description doesn't depend on declaration order.
/// </para>
/// <para>
/// A type whose JSON is written by a converter (a number, a string, an enum, or a custom <c>JsonConverter</c>) is
/// described by its name and its converter's name; the hash can't see what a custom converter writes. An object's
/// own CLR name isn't part of it, so renaming a class, or a property whose JSON name stays, changes nothing.
/// </para>
/// </remarks>
internal static class StateContractHash
{
    /// <summary>
    /// Computes the SHA-256 of a state's JSON contract.
    /// </summary>
    /// <param name="typeInfo">The state's metadata.</param>
    /// <returns>The hash, as 64 lowercase hexadecimal digits.</returns>
    public static string Compute(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        var description = new StringBuilder();
        Describe(typeInfo, description, []);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(description.ToString())));
    }

    private static void Describe(JsonTypeInfo typeInfo, StringBuilder description, Dictionary<Type, int> seen)
    {
        // A type seen before is a back-reference to it, so a state that reaches itself is described once.
        if (seen.TryGetValue(typeInfo.Type, out var index))
        {
            description.Append('#').Append(index);
            return;
        }

        seen.Add(typeInfo.Type, seen.Count);
        var options = typeInfo.Options;
        switch (typeInfo.Kind)
        {
            case JsonTypeInfoKind.Object:
                DescribeObject(typeInfo, description, seen);
                break;
            case JsonTypeInfoKind.Enumerable:
                description.Append('[');
                Describe(options.GetTypeInfo(typeInfo.ElementType!), description, seen);
                description.Append(']');
                break;
            case JsonTypeInfoKind.Dictionary:
                description.Append('<');
                Describe(options.GetTypeInfo(typeInfo.KeyType!), description, seen);
                description.Append(',');
                Describe(options.GetTypeInfo(typeInfo.ElementType!), description, seen);
                description.Append('>');
                break;
            default:
                DescribeValue(typeInfo, description);
                break;
        }

        if (typeInfo.PolymorphismOptions is { } polymorphism)
        {
            DescribePolymorphism(polymorphism, options, description, seen);
        }
    }

    // An object: each property, sorted by its JSON name, with whether it's required or nullable, and its type.
    private static void DescribeObject(JsonTypeInfo typeInfo, StringBuilder description, Dictionary<Type, int> seen)
    {
        description.Append('{');
        foreach (var property in typeInfo.Properties.OrderBy(property => property.Name, StringComparer.Ordinal))
        {
            description
                .Append(Quote(property.Name))
                .Append(property.IsRequired ? "!" : string.Empty)
                .Append(property.IsSetNullable ? "?" : string.Empty)
                .Append(':');
            if (property.CustomConverter is { } converter)
            {
                description.Append("converter ").Append(Name(converter.GetType())).Append(' ');
            }

            Describe(typeInfo.Options.GetTypeInfo(property.PropertyType), description, seen);
            description.Append(';');
        }

        description.Append('}');
    }

    // A polymorphic type's discriminator property, and each derived type, sorted by its discriminator.
    private static void DescribePolymorphism(
        JsonPolymorphismOptions polymorphism,
        JsonSerializerOptions options,
        StringBuilder description,
        Dictionary<Type, int> seen)
    {
        description.Append("|polymorphic ").Append(Quote(polymorphism.TypeDiscriminatorPropertyName)).Append('(');
        foreach (var derived in polymorphism.DerivedTypes
            .Select(derived => (Discriminator: Discriminator(derived.TypeDiscriminator), derived.DerivedType))
            .OrderBy(derived => derived.Discriminator, StringComparer.Ordinal))
        {
            description.Append(derived.Discriminator).Append('=');
            Describe(options.GetTypeInfo(derived.DerivedType), description, seen);
            description.Append(';');
        }

        description.Append(')');
    }

    // A value written by its converter: its name and the converter's, and an enum's members, whose names or numbers
    // are what's stored.
    private static void DescribeValue(JsonTypeInfo typeInfo, StringBuilder description)
    {
        var type = Nullable.GetUnderlyingType(typeInfo.Type) ?? typeInfo.Type;
        description.Append('(');
        if (type.IsEnum)
        {
            description.Append("enum ").Append(Name(Enum.GetUnderlyingType(type))).Append(' ');
            foreach (var member in Enum.GetNames(type).Order(StringComparer.Ordinal))
            {
                description
                    .Append(member)
                    .Append('=')
                    .Append(Enum.Format(type, Enum.Parse(type, member), "D"))
                    .Append(',');
            }
        }
        else
        {
            description.Append(Name(type));
        }

        if (type != typeInfo.Type)
        {
            description.Append('?');
        }

        description.Append(" converter ").Append(Name(typeInfo.Converter.GetType().IsGenericType
            ? typeInfo.Converter.GetType().GetGenericTypeDefinition()
            : typeInfo.Converter.GetType())).Append(')');
    }

    // A type's full name, without assembly names or versions, so a new runtime doesn't change it.
    private static string Name(Type type)
    {
        if (type.IsArray)
        {
            return $"{Name(type.GetElementType()!)}[{new string(',', type.GetArrayRank() - 1)}]";
        }

        if (!type.IsGenericType || type.IsGenericTypeDefinition)
        {
            return type.FullName ?? type.Name;
        }

        var definition = type.GetGenericTypeDefinition();
        return $"{definition.FullName ?? definition.Name}[{string.Join(',', type.GetGenericArguments().Select(Name))}]";
    }

    private static string Discriminator(object? discriminator) => discriminator switch
    {
        null => "-",
        string text => Quote(text),
        _ => Convert.ToString(discriminator, System.Globalization.CultureInfo.InvariantCulture) ?? "-",
    };

    private static string Quote(string? text) =>
        text is null ? "-" : $"\"{JsonEncodedText.Encode(text).ToString()}\"";
}
