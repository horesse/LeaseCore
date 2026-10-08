<#outputformat "plainText">
<#assign requiredActionsText><#if requiredActions??><#list requiredActions><#items as reqActionItem>${msg("requiredAction.${reqActionItem}")}<#sep>, </#sep></#items></#list></#if></#assign>
</#outputformat>
<#import "template.ftl" as layout>
<@layout.emailLayout>
<@layout.heading msg("leasecoreExecuteActionsTitle")/>
<@layout.paragraph>${msg("leasecoreExecuteActionsIntro", realmName, user.username, requiredActionsText)}</@layout.paragraph>
<@layout.button href=link label=msg("leasecoreExecuteActionsButton")/>
<@layout.paragraph>${msg("leasecoreLinkExpires", linkExpirationFormatter(linkExpiration))}</@layout.paragraph>
<@layout.paragraph muted=true>${msg("leasecoreExecuteActionsIgnore")}</@layout.paragraph>
<@layout.linkFallback href=link/>
</@layout.emailLayout>
