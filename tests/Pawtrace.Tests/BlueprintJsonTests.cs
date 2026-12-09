using BlaizioNw.Ui;
using static Pawtrace.Tests.Samples;

namespace Pawtrace.Tests;

/// <summary>AgentBlueprint.ToJson / FromJson: the shape a server serves at GET /blueprint.</summary>
public class BlueprintJsonTests
{
    private static AgentBlueprint Full() => new("Support agent")
    {
        Description = "Answers order and billing questions.",
        Model = "gpt-4o-mini",
        Instructions = "You are a support agent.\n\n- Be brief.\n- \"Quote\" and é.",
        Tools =
        [
            new AgentTool("lookup_customer", "Finds the customer."),
            new AgentTool("issue_refund", "Refunds an order.")
            {
                RequiresApproval = true,
                ParametersJson = "{\n  \"type\": \"object\",\n  \"properties\": {\n    \"order_id\": {\n      \"type\": \"string\"\n    }\n  },\n  \"required\": [\n    \"order_id\"\n  ]\n}",
            },
            new AgentTool("legacy", "Its schema is not JSON.") { ParametersJson = "order_id: string" },
        ],
        Guardrails =
        [
            new AgentGuardrail("PII filter", GuardrailStage.Input, "Masks card numbers."),
            new AgentGuardrail("Policy and tone check", GuardrailStage.Output),
            new AgentGuardrail("Argument check", GuardrailStage.Tool, "Checks tool arguments."),
        ],
        SubAgents =
        [
            new AgentBlueprint("Billing specialist")
            {
                ToolName = "billing_specialist",
                Model = "gpt-4o-mini",
                Tools = [new AgentTool("calculate_refund") { RequiresApproval = true }],
                SubAgents = [new AgentBlueprint("Ledger")],
            },
        ],
        DataSources = [new AgentDataSource("Help centre", "Articles.")],
    };

    [Fact]
    public void A_blueprint_round_trips()
    {
        var json = Full().ToJson();
        var back = AgentBlueprint.FromJson(json);

        Assert.Equal(json, back.ToJson());
        Assert.Equal("Support agent", back.Name);
        Assert.Equal(("gpt-4o-mini", "Answers order and billing questions."), (back.Model, back.Description));
        Assert.Equal(Full().Instructions, back.Instructions);
        Assert.Equal(["lookup_customer", "issue_refund", "legacy"], back.Tools.Select(t => t.Name));
        Assert.True(back.FindTool("issue_refund")!.RequiresApproval);
        Assert.False(back.FindTool("lookup_customer")!.RequiresApproval);
        Assert.Null(back.FindTool("lookup_customer")!.ParametersJson);
        Assert.Equal(Full().Tools[1].ParametersJson, back.FindTool("issue_refund")!.ParametersJson);
        Assert.Equal("order_id: string", back.FindTool("legacy")!.ParametersJson);
        Assert.Equal([GuardrailStage.Input, GuardrailStage.Output, GuardrailStage.Tool], back.Guardrails.Select(g => g.Stage));
        Assert.Null(back.Guardrails[1].Description);
        var billing = Assert.Single(back.SubAgents);
        Assert.Equal(("Billing specialist", "billing_specialist"), (billing.Name, billing.ToolName));
        Assert.True(billing.FindTool("calculate_refund")!.RequiresApproval);
        Assert.Equal("Ledger", Assert.Single(billing.SubAgents).Name);
        Assert.Equal(("Help centre", "Articles."), (back.DataSources[0].Name, back.DataSources[0].Description));
    }

    [Fact]
    public void The_json_is_the_documented_shape()
    {
        var json = Full().ToJson();

        Assert.StartsWith("{\n  \"format\": \"pawtrace.blueprint\",\n  \"version\": 1,\n  \"agent\": {\n    \"name\": \"Support agent\",", json.Replace("\r\n", "\n"));
        Assert.Contains("\"requiresApproval\": true", json);
        Assert.Contains("\"parameters\": {", json);
        Assert.Contains("\"stage\": \"output\"", json);
        Assert.Contains("\"toolName\": \"billing_specialist\"", json);
        Assert.DoesNotContain("null", json);
    }

    [Fact]
    public void Unknown_fields_are_ignored_and_missing_ones_default()
    {
        var back = AgentBlueprint.FromJson("""
            {"format":"pawtrace.blueprint","version":1,"generator":"my-server","agent":{"name":"A","color":"red",
             "tools":[{"name":"t","extra":[1,2]}],"guardrails":[{"name":"g"}]}}
            """);

        Assert.Equal("A", back.Name);
        Assert.Equal("t", Assert.Single(back.Tools).Name);
        Assert.Equal(GuardrailStage.Input, Assert.Single(back.Guardrails).Stage);
        Assert.Empty(back.SubAgents);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"format\":\"something.else\",\"version\":1,\"agent\":{\"name\":\"A\"}}")]
    [InlineData("{\"format\":\"pawtrace.blueprint\",\"version\":2,\"agent\":{\"name\":\"A\"}}")]
    [InlineData("{\"format\":\"pawtrace.blueprint\",\"version\":1}")]
    [InlineData("{\"format\":\"pawtrace.blueprint\",\"version\":1,\"agent\":{\"name\":\"\"}}")]
    [InlineData("{\"format\":\"pawtrace.blueprint\",\"version\":1,\"agent\":{\"name\":\"A\",\"guardrails\":[{\"name\":\"g\",\"stage\":\"later\"}]}}")]
    public void Anything_else_is_a_format_error(string json) =>
        Assert.Throws<FormatException>(() => AgentBlueprint.FromJson(json));

    [Fact]
    public void A_sub_agent_called_as_a_tool_lights_up_like_a_hand_off()
    {
        var blueprint = new AgentBlueprint("Support agent")
        {
            Tools = [new AgentTool("lookup_customer")],
            SubAgents = [new AgentBlueprint("Billing specialist") { ToolName = "billing_specialist" }],
        };
        var run = new FlowRun(T0,
        [
            Step("t1", ChatRunStepKind.Tool, "lookup_customer", 0, 1),
            Step("t2", ChatRunStepKind.Tool, "billing_specialist", 1, 2, output: "Full refund"),
        ], At(3));

        var state = AgentFlowState.Compute(blueprint, run);

        Assert.Equal(FlowIds.SubAgent("Billing specialist"), state.NodeOf("t2"));
        Assert.Equal(FlowState.Done, state.Node(FlowIds.SubAgent("Billing specialist")).State);
        Assert.Equal(1, state.Node(FlowIds.SubAgent("Billing specialist")).CallCount);
        Assert.Same(blueprint.SubAgents[0], blueprint.FindSubAgentByTool("billing_specialist"));
        Assert.Null(blueprint.FindSubAgentByTool("Billing specialist"));
    }
}
