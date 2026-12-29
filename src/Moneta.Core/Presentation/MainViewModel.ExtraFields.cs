namespace Moneta.Core.Presentation;

public interface IExtraFieldUsage
{
    bool ExtraFieldInUse(Guid id);
}

public sealed partial class MainViewModel
{
    public IReadOnlyList<ExtraFieldDefinition> ExtraFieldDefinitions => _document?.ExtraFieldDefinitions ?? [];

    public void SetExtraFieldDefinitions(IReadOnlyList<ExtraFieldDefinition> definitions)
    {
        var document = TransferContext();
        var revised = definitions.ToArray();
        ExtraFields.ValidateDefinitions(revised, ExtraFieldDefinitions);
        if (ExtraFieldDefinitions.SequenceEqual(revised)) return;
        var byId = revised.ToDictionary(value => value.Id);
        foreach (var previous in ExtraFieldDefinitions)
        {
            if (byId.TryGetValue(previous.Id, out var next) && previous.Kind == next.Kind && previous.Formula == next.Formula) continue;
            if ((_source is IExtraFieldUsage usage ? usage.ExtraFieldInUse(previous.Id) : document.OperationCount > 0) ||
                _pending.Values.Any(change => ExtraFields.Decode(change.Value.ExtraValues).ContainsKey(previous.Id)) ||
                document.Schedules.Any(plan => ExtraFields.Decode(plan.TemplateExtraValues).ContainsKey(previous.Id)))
                throw new InvalidOperationException(L.Get("ExtraFields.InUse"));
        }
        PublishCatalog(document with { ExtraFieldDefinitions = Array.AsReadOnly(revised) }, "ExtraFields.Title");
        _clipboard = null;
    }
}
