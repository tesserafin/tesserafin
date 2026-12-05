using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using Tesserafin.Common.Plugins;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Net;
using Tesserafin.Controller.Net.WebSocketMessages;
using Tesserafin.Extensions;
using Tesserafin.Model.ApiClient;
using Tesserafin.Model.Session;
using Tesserafin.Server.Migrations;

namespace Tesserafin.Server.Filters
{
    /// <summary>
    /// Add models not directly used by the API, but used for discovery and websockets.
    /// </summary>
    public class AdditionalModelFilter : IDocumentFilter
    {
        // Array of options that should not be visible in the api spec.
        private static readonly Type[] _ignoredConfigurations = [typeof(MigrationOptions), typeof(Tesserafin.Model.Branding.BrandingOptions)];
        private readonly IServerConfigurationManager _serverConfigurationManager;

        /// <summary>
        /// Initializes a new instance of the <see cref="AdditionalModelFilter"/> class.
        /// </summary>
        /// <param name="serverConfigurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
        public AdditionalModelFilter(IServerConfigurationManager serverConfigurationManager)
        {
            _serverConfigurationManager = serverConfigurationManager;
        }

        /// <inheritdoc />
        public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
        {
            context.SchemaGenerator.GenerateSchema(typeof(IPlugin), context.SchemaRepository);

            var webSocketTypes = typeof(WebSocketMessage).Assembly.GetTypes()
                .Where(t => t.IsSubclassOf(typeof(WebSocketMessage))
                            && !t.IsGenericType
                            && t != typeof(WebSocketMessageInfo))
                .ToList();

            var inboundWebSocketSchemas = new List<IOpenApiSchema>();
            var inboundWebSocketDiscriminators = new Dictionary<string, OpenApiSchemaReference>();
            foreach (var type in webSocketTypes.Where(t => typeof(IInboundWebSocketMessage).IsAssignableFrom(t)))
            {
                var messageType = (SessionMessageType?)type.GetProperty(nameof(WebSocketMessage.MessageType))?.GetCustomAttribute<DefaultValueAttribute>()?.Value;
                if (messageType is null)
                {
                    continue;
                }

                var schema = context.SchemaGenerator.GenerateSchema(type, context.SchemaRepository);
                inboundWebSocketSchemas.Add(schema);
                if (schema is OpenApiSchemaReference schemaRef)
                {
                    inboundWebSocketDiscriminators[messageType.ToString()!] = schemaRef;
                }
            }

            var inboundWebSocketMessageSchema = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "Represents the list of possible inbound websocket types",
                OneOf = inboundWebSocketSchemas,
                Discriminator = new OpenApiDiscriminator
                {
                    PropertyName = nameof(WebSocketMessage.MessageType),
                    Mapping = inboundWebSocketDiscriminators
                }
            };

            context.SchemaRepository.AddDefinition(nameof(InboundWebSocketMessage), inboundWebSocketMessageSchema);

            var outboundWebSocketSchemas = new List<IOpenApiSchema>();
            var outboundWebSocketDiscriminators = new Dictionary<string, OpenApiSchemaReference>();
            foreach (var type in webSocketTypes.Where(t => typeof(IOutboundWebSocketMessage).IsAssignableFrom(t)))
            {
                var messageType = (SessionMessageType?)type.GetProperty(nameof(WebSocketMessage.MessageType))?.GetCustomAttribute<DefaultValueAttribute>()?.Value;
                if (messageType is null)
                {
                    continue;
                }

                var schema = context.SchemaGenerator.GenerateSchema(type, context.SchemaRepository);
                outboundWebSocketSchemas.Add(schema);
                if (schema is OpenApiSchemaReference schemaRef)
                {
                    outboundWebSocketDiscriminators.Add(messageType.ToString()!, schemaRef);
                }
            }

            var outboundWebSocketMessageSchema = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "Represents the list of possible outbound websocket types",
                OneOf = outboundWebSocketSchemas,
                Discriminator = new OpenApiDiscriminator
                {
                    PropertyName = nameof(WebSocketMessage.MessageType),
                    Mapping = outboundWebSocketDiscriminators
                }
            };

            context.SchemaRepository.AddDefinition(nameof(OutboundWebSocketMessage), outboundWebSocketMessageSchema);
            context.SchemaRepository.AddDefinition(
                nameof(WebSocketMessage),
                new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Description = "Represents the possible websocket types",
                    OneOf = new List<IOpenApiSchema>
                    {
                        new OpenApiSchemaReference(nameof(InboundWebSocketMessage), null, null),
                        new OpenApiSchemaReference(nameof(OutboundWebSocketMessage), null, null)
                    }
                });

            context.SchemaGenerator.GenerateSchema(typeof(ServerDiscoveryInfo), context.SchemaRepository);

            foreach (var configuration in _serverConfigurationManager.GetConfigurationStores())
            {
                if (_ignoredConfigurations.IndexOf(configuration.ConfigurationType) != -1)
                {
                    continue;
                }

                context.SchemaGenerator.GenerateSchema(configuration.ConfigurationType, context.SchemaRepository);
            }
        }
    }
}
