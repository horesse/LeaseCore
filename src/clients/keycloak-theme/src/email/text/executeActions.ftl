<#ftl output_format="plainText">
<#assign requiredActionsText><#if requiredActions??><#list requiredActions><#items as reqActionItem>${msg("requiredAction.${reqActionItem}")}<#sep>, </#sep></#items></#list></#if></#assign>
${msg("leasecoreExecuteActionsTitle")}

${msg("leasecoreExecuteActionsIntro", realmName, user.username, requiredActionsText)}

${link}

${msg("leasecoreLinkExpires", linkExpirationFormatter(linkExpiration))}

${msg("leasecoreExecuteActionsIgnore")}
