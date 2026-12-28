using System.Text.Json;
using Avalonia.Headless.XUnit;
using k8s.Models;
using KubeUI.App.Shell.Navigation;
using KubeUI.Features.GatewayApi;
using KubeUI.Features.Resources;
using KubeUI.Kubernetes;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace KubeUI.Features.GatewayApi.Tests;

public sealed class GatewayApiConfigTests
{
    private const string StandardGroup = "gateway.networking.k8s.io";
    private const string ExperimentalGroup = "gateway.networking.x-k8s.io";

    [AvaloniaFact]
    public void dependency_injection_registers_one_config_per_gateway_api_crd_identity()
    {
        var actual = Application.Current.GetTestServices()
            .GetServices<CustomResourceConfig>()
            .Where(static config => config.ApiGroup is StandardGroup or ExperimentalGroup)
            .Select(static config => (config.ApiGroup, config.ApiVersion, config.KindName))
            .OrderBy(static identity => identity.ApiGroup, StringComparer.Ordinal)
            .ThenBy(static identity => identity.KindName, StringComparer.Ordinal)
            .ToArray();

        (string? ApiGroup, string? ApiVersion, string? KindName)[] expected =
        [
            (StandardGroup, null, "BackendTLSPolicy"),
            (StandardGroup, null, "GRPCRoute"),
            (StandardGroup, null, "Gateway"),
            (StandardGroup, null, "GatewayClass"),
            (StandardGroup, null, "HTTPRoute"),
            (StandardGroup, null, "ListenerSet"),
            (StandardGroup, null, "ReferenceGrant"),
            (StandardGroup, null, "TCPRoute"),
            (StandardGroup, null, "TLSRoute"),
            (StandardGroup, null, "UDPRoute"),
            (ExperimentalGroup, null, "XBackend"),
            (ExperimentalGroup, null, "XBackendTrafficPolicy"),
            (ExperimentalGroup, null, "XMesh"),
        ];

        actual.ShouldBe(expected);
    }

    [AvaloniaFact]
    public void gateway_api_configs_include_resource_list_columns_in_expected_order()
    {
        (string Kind, bool Namespaced, string[] Columns)[] expected =
        [
            ("BackendTLSPolicy", true, ["name", "namespace", "target-services", "validation", "age"]),
            ("GRPCRoute", true, ["name", "namespace", "hostnames", "parent-gateways", "rules", "age"]),
            ("Gateway", true, ["name", "namespace", "addresses", "programmed", "listeners", "age"]),
            ("GatewayClass", false, ["name", "controller", "accepted", "age"]),
            ("HTTPRoute", true, ["name", "namespace", "hostnames", "parent-gateways", "rules", "age"]),
            ("ListenerSet", true, ["name", "namespace", "parent-gateway", "listener-count", "attached-routes", "age"]),
            ("ReferenceGrant", true, ["name", "namespace", "from", "to", "age"]),
            ("TCPRoute", true, ["name", "namespace", "parent-gateways", "age"]),
            ("TLSRoute", true, ["name", "namespace", "hostnames", "parent-gateways", "age"]),
            ("UDPRoute", true, ["name", "namespace", "parent-gateways", "age"]),
        ];

        var configurations = Application.Current.GetTestServices()
            .GetServices<CustomResourceConfig>()
            .Where(static config => config.ApiGroup == StandardGroup)
            .ToArray();

        foreach (var (kind, namespaced, columns) in expected)
        {
            var config = configurations.Single(config => config.KindName == kind);
            config.Configure(CreateDefinition(StandardGroup, "v1", kind, "standard", namespaced));
            config.Columns().Select(static column => column.Key).ShouldBe(columns);
        }
    }

    [AvaloniaFact]
    public void gateway_columns_read_addresses_listener_counts_and_conditions_from_the_resource()
    {
        var config = new GatewayConfig();
        config.Configure(CreateDefinition(StandardGroup, "v1", "Gateway", "standard"));
        var columns = config.Columns().ToDictionary(static column => column.Key);
        var resource = new GenericKubernetesObject
        {
            Properties = new Dictionary<string, JsonElement>
            {
                ["spec"] = ParseElement("""{"listeners":[{},{}]}"""),
                ["status"] = ParseElement(
                    """{"addresses":[{"type":"IPAddress","value":"192.0.2.1"},{"type":"IPAddress","value":"192.0.2.2"}],"conditions":[{"type":"Programmed","status":"True"}]}"""),
            },
        };

        columns["addresses"].DisplayValue(resource).ShouldBe("192.0.2.1, 192.0.2.2");
        columns["programmed"].DisplayValue(resource).ShouldBe("True");
        columns["listeners"].DisplayValue(resource).ShouldBe("2");

        var listenerSet = new ListenerSetConfig();
        listenerSet.Configure(CreateDefinition(StandardGroup, "v1", "ListenerSet", "standard"));
        var attachedRoutes = listenerSet.Columns().Single(static column => column.Key == "attached-routes");
        var listenerResource = new GenericKubernetesObject
        {
            Properties = new Dictionary<string, JsonElement>
            {
                ["spec"] = ParseElement("""{"parentRef":{"name":"example-gateway"}}"""),
                ["status"] = ParseElement("""{"listeners":[{"attachedRoutes":2},{"attachedRoutes":3}]}"""),
            },
        };
        var httpRoute = new HTTPRouteConfig();
        httpRoute.Configure(CreateDefinition(StandardGroup, "v1", "HTTPRoute", "standard"));
        var parentGateways = httpRoute.Columns().Single(static column => column.Key == "parent-gateways");
        var routeResource = new GenericKubernetesObject
        {
            Properties = new Dictionary<string, JsonElement>
            {
                ["spec"] = ParseElement("""{"parentRefs":[{"name":"gateway-a"},{"name":"gateway-b"}]}"""),
            },
        };
        parentGateways.DisplayValue(routeResource).ShouldBe("gateway-a, gateway-b");

        listenerSet.Columns().Single(static column => column.Key == "parent-gateway").DisplayValue(listenerResource)
            .ShouldBe("example-gateway");
        attachedRoutes.DisplayValue(listenerResource).ShouldBe("5");
    }

    [AvaloniaFact]
    public void gateway_conditions_and_reference_grants_tolerate_unexpected_shapes()
    {
        var gateway = new GatewayConfig();
        gateway.Configure(CreateDefinition(StandardGroup, "v1", "Gateway", "standard"));
        var programmed = gateway.Columns().Single(static column => column.Key == "programmed");
        programmed.DisplayValue(new GenericKubernetesObject
        {
            Properties = new Dictionary<string, JsonElement>
            {
                ["status"] = ParseElement("""{"conditions":[{"type":42,"status":"True"}]}"""),
            },
        }).ShouldBeEmpty();

        var referenceGrant = new ReferenceGrantConfig();
        referenceGrant.Configure(CreateDefinition(StandardGroup, "v1beta1", "ReferenceGrant", "standard"));
        var columns = referenceGrant.Columns().ToDictionary(static column => column.Key);
        var resource = new GenericKubernetesObject
        {
            Properties = new Dictionary<string, JsonElement>
            {
                ["spec"] = ParseElement(
                    """{"from":[{"group":"gateway.networking.k8s.io","kind":"HTTPRoute","namespace":"default"}],"to":[{"group":"","kind":"Service"}]}"""),
            },
        };
        columns["from"].DisplayValue(resource).ShouldBe("gateway.networking.k8s.io/HTTPRoute:default");
        columns["to"].DisplayValue(resource).ShouldBe("core/Service");
    }

    [AvaloniaFact]
    public void experimental_gateway_kinds_preserve_crd_printer_columns()
    {
        var definition = CreateDefinition(ExperimentalGroup, "v1alpha1", "XBackend", "experimental");
        definition.Spec.Versions[0].AdditionalPrinterColumns =
        [
            new V1CustomResourceColumnDefinition
            {
                Name = "Phase",
                Type = "string",
                JsonPath = ".status.phase",
            },
        ];
        var config = new XBackendConfig();
        config.Configure(definition);

        config.Columns().Select(static column => column.Key).ShouldBe(["name", "namespace", "phase", "age"]);
    }

    [AvaloniaFact]
    public void attached_route_sum_does_not_wrap_when_listener_counts_are_large()
    {
        var config = new ListenerSetConfig();
        config.Configure(CreateDefinition(StandardGroup, "v1", "ListenerSet", "standard"));
        var attachedRoutes = config.Columns().Single(static column => column.Key == "attached-routes");
        var resource = new GenericKubernetesObject
        {
            Properties = new Dictionary<string, JsonElement>
            {
                ["status"] = ParseElement(
                    """{"listeners":[{"attachedRoutes":2147483647},{"attachedRoutes":2147483647}]}"""),
            },
        };

        attachedRoutes.DisplayValue(resource).ShouldBe("4294967294");
    }

    [AvaloniaFact]
    public async Task kind_configs_create_their_own_parseable_starter_templates()
    {
        using var workspace = await Application.Current.CreateClusterAsync(connect: false);
        (string Group, string Version, string Kind, string Property)[] expected =
        [
            (StandardGroup, "v1", "BackendTLSPolicy", "targetRefs"),
            (StandardGroup, "v1", "Gateway", "gatewayClassName"),
            (StandardGroup, "v1", "GatewayClass", "controllerName"),
            (StandardGroup, "v1", "GRPCRoute", "parentRefs"),
            (StandardGroup, "v1", "HTTPRoute", "parentRefs"),
            (StandardGroup, "v1", "ListenerSet", "parentRef"),
            (StandardGroup, "v1beta1", "ReferenceGrant", "from"),
            (StandardGroup, "v1", "TCPRoute", "parentRefs"),
            (StandardGroup, "v1", "TLSRoute", "parentRefs"),
            (StandardGroup, "v1", "UDPRoute", "parentRefs"),
            (ExperimentalGroup, "v1alpha1", "XBackend", "type"),
            (ExperimentalGroup, "v1alpha1", "XBackendTrafficPolicy", "targetRefs"),
            (ExperimentalGroup, "v1alpha1", "XMesh", "controllerName"),
        ];

        var configurations = Application.Current.GetTestServices()
            .GetServices<CustomResourceConfig>()
            .Where(static config => config.ApiGroup is StandardGroup or ExperimentalGroup)
            .ToArray();
        foreach (var (group, version, kind, property) in expected)
        {
            var config = configurations.Single(config => config.ApiGroup == group && config.KindName == kind);
            config.ApiVersion.ShouldBeNull();
            config.Configure(CreateDefinition(group, version, kind, group == ExperimentalGroup ? "experimental" : "standard"));
            config.Navigation.SectionId.ShouldBe(NavigationSections.NetworkId);
            config.Navigation.Groups.Select(static navigationGroup => navigationGroup.Id)
                .ShouldBe(group == ExperimentalGroup ? ["gateway", "experimental"] : ["gateway"]);

            config.Initialize(workspace);
            var resource = config.CreateNewResource();
            resource.ApiVersion.ShouldBe($"{group}/{version}");
            resource.Kind.ShouldBe(kind);
            resource.Properties["spec"].ValueKind.ShouldBe(JsonValueKind.Object);
            resource.Properties["spec"].TryGetProperty(property, out _).ShouldBeTrue();
        }
    }

    [AvaloniaFact]
    public void experimental_api_group_uses_nested_experimental_navigation_group()
    {
        var standard = new HTTPRouteConfig();
        standard.Configure(CreateDefinition(StandardGroup, "v1", "HTTPRoute", "standard"));
        standard.Navigation.SectionId.ShouldBe(NavigationSections.NetworkId);
        standard.Navigation.Groups.Select(static group => group.Id).ShouldBe(["gateway"]);
        standard.Navigation.Groups[0].Order.ShouldBe(10);
        standard.Navigation.Groups[0].SvgIcon.ShouldBe(GatewayApiCustomResourceConfig.IconAssetPath);

        var experimental = new HTTPRouteConfig();
        experimental.Configure(CreateDefinition(StandardGroup, "v1", "HTTPRoute", "experimental"));
        experimental.Navigation.SectionId.ShouldBe(NavigationSections.NetworkId);
        experimental.Navigation.Groups.Select(static group => group.Id).ShouldBe(["gateway"]);
        experimental.Navigation.Groups[0].SvgIcon.ShouldBe(GatewayApiCustomResourceConfig.IconAssetPath);

        var xKind = new XBackendConfig();
        xKind.Configure(CreateDefinition(ExperimentalGroup, "v1alpha1", "XBackend", "experimental"));
        xKind.Navigation.SectionId.ShouldBe(NavigationSections.NetworkId);
        xKind.Navigation.Groups.Select(static group => group.Id).ShouldBe(["gateway", "experimental"]);
        xKind.Navigation.Groups[0].SvgIcon.ShouldBe(GatewayApiCustomResourceConfig.IconAssetPath);
    }

    [AvaloniaFact]
    public void gateway_configs_match_served_versions_other_than_the_storage_version()
    {
        var config = new TCPRouteConfig();
        var definition = CreateDefinition(StandardGroup, "v1alpha2", "TCPRoute", "experimental");

        config.Matches(definition).ShouldBeTrue();
        config.Configure(definition);
        config.Kind.ApiVersion.ShouldBe("v1alpha2");
        config.Navigation.Groups.Select(static group => group.Id).ShouldBe(["gateway"]);
    }

    private static V1CustomResourceDefinition CreateDefinition(
        string group,
        string version,
        string kind,
        string channel,
        bool namespaced = true)
        => new()
        {
            Metadata = new V1ObjectMeta
            {
                Name = $"{kind.ToLowerInvariant()}s.{group}",
                Annotations = new Dictionary<string, string> { ["gateway.networking.k8s.io/channel"] = channel },
            },
            Spec = new V1CustomResourceDefinitionSpec
            {
                Group = group,
                Names = new V1CustomResourceDefinitionNames { Kind = kind, Plural = $"{kind.ToLowerInvariant()}s" },
                Scope = namespaced ? "Namespaced" : "Cluster",
                Versions =
                [
                    new V1CustomResourceDefinitionVersion
                    {
                        Name = version,
                        Served = true,
                        Storage = true,
                    }
                ],
            }
        };

    private static JsonElement ParseElement(string json)
        => JsonElement.Parse(json);
}
