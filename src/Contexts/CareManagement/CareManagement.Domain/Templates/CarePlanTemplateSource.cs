namespace CareManagement.Domain.Templates;

/// <summary>
/// The text of one template file and its name, the input of <see cref="CarePlanTemplateCatalog.Load"/>. The name
/// must be <c>&lt;code&gt;.v&lt;version&gt;.json</c>, for example <c>heart-failure.v1.json</c>.
/// </summary>
/// <param name="Name">The file name, used to check the code and version and to name the file in load errors.</param>
/// <param name="Json">The template as JSON.</param>
public sealed record CarePlanTemplateSource(string Name, string Json);
