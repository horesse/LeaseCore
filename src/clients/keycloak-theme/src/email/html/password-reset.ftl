<#import "template.ftl" as layout>
<@layout.emailLayout>
<@layout.heading msg("leasecorePasswordResetTitle")/>
<@layout.paragraph>${msg("leasecorePasswordResetIntro", realmName, user.username)}</@layout.paragraph>
<@layout.button href=link label=msg("leasecorePasswordResetButton")/>
<@layout.paragraph>${msg("leasecoreLinkExpires", linkExpirationFormatter(linkExpiration))}</@layout.paragraph>
<@layout.paragraph muted=true>${msg("leasecorePasswordResetIgnore")}</@layout.paragraph>
<@layout.linkFallback href=link/>
</@layout.emailLayout>
