using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ContentFactory.Web.Helpers;

public static class ModelStateExtensions
{
    /// <summary>
    /// Mappa un errore di dominio sul campo corrispondente. Se il campo non esiste nel form
    /// l'errore va nel riepilogo generale (chiave vuota). Le chiavi "Scenes[i].X" sono sempre campi del form.
    /// </summary>
    public static void AddDomainError(
        this ModelStateDictionary modelState, string field, string message, params string[] formFields)
    {
        var isFormField = formFields.Contains(field)
            || field.StartsWith("Scenes[", StringComparison.Ordinal);

        modelState.AddModelError(isFormField ? field : string.Empty, message);
    }
}