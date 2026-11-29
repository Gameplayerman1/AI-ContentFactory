using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ContentFactory.Web.Helpers;

/// <summary>Trasforma KeyNotFoundException (entità inesistente) in una risposta 404.</summary>
public sealed class NotFoundOnKeyNotFoundAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is KeyNotFoundException)
        {
            context.Result = new NotFoundResult();
            context.ExceptionHandled = true;
        }
    }
}