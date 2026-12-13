using FluentValidation;

namespace TradeStation.Api.Hosting;

/// <summary>Runs the registered FluentValidation validator for any endpoint argument that has one.</summary>
internal static class ValidationFilter
{
    public static EndpointFilterDelegate Factory(EndpointFilterFactoryContext context, EndpointFilterDelegate next)
    {
        var validated = context.MethodInfo.GetParameters()
            .Select((p, i) => (Index: i, Type: typeof(IValidator<>).MakeGenericType(p.ParameterType)))
            .Where(x => context.ApplicationServices.GetService(x.Type) is not null)
            .ToList();
        if (validated.Count == 0)
        {
            return next;
        }

        return async invocation =>
        {
            foreach (var (index, validatorType) in validated)
            {
                var argument = invocation.Arguments[index];
                if (argument is null)
                {
                    return Errors.Result(invocation.HttpContext, 400, "REQUEST_INVALID", "A request body is required.");
                }

                var validator = (IValidator)invocation.HttpContext.RequestServices.GetRequiredService(validatorType);
                var result = await validator.ValidateAsync(new ValidationContext<object>(argument), invocation.HttpContext.RequestAborted);
                if (!result.IsValid)
                {
                    return Errors.Result(
                        invocation.HttpContext, 400, "VALIDATION_FAILED", "The request is invalid.", Errors.ToDetails(new ValidationException(result.Errors)));
                }
            }

            return await next(invocation);
        };
    }
}
