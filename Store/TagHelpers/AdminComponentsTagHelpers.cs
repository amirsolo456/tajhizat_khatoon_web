using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Store.TagHelpers;

// The original Razor markup supplies typed cells and form contents; these components own all layout/ARIA.
[HtmlTargetElement("table",Attributes="admin-table")]
public sealed class AdminTableTagHelper : TagHelper
{
    [HtmlAttributeName("admin-table")] public string Label {get;set;}="جدول اطلاعات";
    public override void Process(TagHelperContext context,TagHelperOutput output)
    {
        output.Attributes.RemoveAll("admin-table");
        output.Attributes.SetAttribute("class","admin-table");
        output.Attributes.SetAttribute("aria-label",Label);
        var wrapper=new TagBuilder("div"){TagRenderMode=TagRenderMode.StartTag};
        wrapper.AddCssClass("admin-table-wrap");
        wrapper.Attributes["role"]="region";
        wrapper.Attributes["aria-label"]=Label;
        wrapper.Attributes["tabindex"]="0";
        output.PreElement.AppendHtml(wrapper);
        output.PostElement.AppendHtml("</div>");
    }
}

[HtmlTargetElement("form",Attributes="admin-filter-bar")]
public sealed class AdminFilterBarTagHelper : TagHelper
{
    public override void Process(TagHelperContext context,TagHelperOutput output)
    {
        output.Attributes.RemoveAll("admin-filter-bar");
        output.Attributes.SetAttribute("class","admin-filter");
        output.Attributes.SetAttribute("method","get");
        output.Attributes.SetAttribute("role","search");
        output.Attributes.SetAttribute("aria-label","فیلترهای فهرست");
    }
}
[HtmlTargetElement("div",Attributes="admin-row-actions")]
public sealed class AdminTableRowActionsTagHelper : TagHelper
{
    public override void Process(TagHelperContext context,TagHelperOutput output)
    {
        output.Attributes.RemoveAll("admin-row-actions");
        output.Attributes.SetAttribute("class","admin-row-actions");
    }
}
