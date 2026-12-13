using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Tiangge.TagHelpers;

[HtmlTargetElement("button", Attributes = "ui-button")]
[HtmlTargetElement("a", Attributes = "ui-button")]
[HtmlTargetElement("summary", Attributes = "ui-button")]
public sealed class ButtonTagHelper : TagHelper
{
    [HtmlAttributeName("ui-button")]
    public string Variant { get; set; } = "soft";

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var existingClasses = output.Attributes["class"]?.Value?.ToString();
        output.Attributes.SetAttribute("class", $"button {Variant} {existingClasses}".TrimEnd());
    }
}
