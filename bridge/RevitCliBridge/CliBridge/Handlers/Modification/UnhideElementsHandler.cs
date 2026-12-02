namespace RevitCliBridge.Handlers.Modification
{
    public class UnhideElementsHandler : HideElementsHandler
    {
        public override string CommandName => "unhide_elements";
        public override string Description => "Unhides elements in a view";
        protected override bool Unhide => true;

        public override string[] Examples => new[]
        {
            "{ \"command\": \"unhide_elements\", \"parameters\": { \"element_ids\": [123, 456] } }",
            "{ \"command\": \"unhide_elements\", \"parameters\": { \"element_ids\": [123, 456], \"view_id\": 789 } }"
        };
    }
}
