namespace DynamicCRUD.CleanArchitecture;

/// <summary>
/// A foreign key whose table is generated in the solution, so the UI shows a dropdown of that table's records (from its
/// lookup endpoint) instead of a number, and their names in lists.
/// </summary>
/// <param name="Property">The foreign-key property, e.g. AccountId.</param>
/// <param name="EntityName">The entity it refers to, e.g. Account.</param>
/// <param name="Resource">That entity's API route, e.g. api/accounts.</param>
/// <param name="Label">Caption for the dropdown and list column, e.g. "Account".</param>
public sealed record ForeignKeyLookup(PropertyDefinition Property, string EntityName, string Resource, string Label)
{
    /// <summary>Key type without nullability, e.g. "int".</summary>
    public string KeyType => Property.ClrType;

    /// <summary>Field holding the chosen record in the dialog, e.g. _accountId.</summary>
    public string Field => "_" + char.ToLowerInvariant(Property.Name[0]) + Property.Name[1..];

    /// <summary>Field holding id → name for the current list page, e.g. _accountIdNames.</summary>
    public string NamesField => Field + "Names";
}
