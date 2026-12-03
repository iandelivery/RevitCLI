namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Optional capability for an <see cref="IBridgeCommand"/> whose view parameter
    /// is gated by a <see cref="ViewPolicy"/>. The schema publishes
    /// <c>eligible_view_types</c> derived from the policy through
    /// <see cref="ViewEligibility.EligibleViewTypes"/>, so the advertised list and
    /// the guard read the same rule. Implementations enforce the policy with
    /// <see cref="ViewEligibility.Evaluate"/> before touching the view.
    /// </summary>
    public interface IViewPolicyCommand
    {
        /// <summary>
        /// The policy applied to the command's view parameter.
        /// </summary>
        ViewPolicy ViewPolicy { get; }
    }
}
