using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace OfficeSupply.Api.Security;

internal static class MutationOpenApiHeaders
{
    public static Task AddAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        var endpoint = context.Description;
        if (endpoint.HttpMethod is not ("POST" or "PUT"))
        {
            return Task.CompletedTask;
        }

        AddHeader(operation, "X-XSRF-TOKEN", "Request token from the same-origin XSRF-TOKEN cookie.");
        if (endpoint.RelativePath?.StartsWith("api/v1/auth/", StringComparison.Ordinal) == true)
        {
            return Task.CompletedTask;
        }

        if (endpoint.HttpMethod == "POST")
        {
            AddHeader(operation, "Idempotency-Key", "UUID for the mutation intent.", "uuid");
        }

        if (endpoint.ParameterDescriptions.Any(parameter => parameter.Source == BindingSource.Path && parameter.Name == "id"))
        {
            AddHeader(operation, "If-Match", "One strong ETag for the current resource version.");
        }

        return Task.CompletedTask;
    }

    private static void AddHeader(OpenApiOperation operation, string name, string description, string? format = null)
    {
        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = name,
            In = ParameterLocation.Header,
            Required = true,
            Description = description,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = format }
        });
    }
}
