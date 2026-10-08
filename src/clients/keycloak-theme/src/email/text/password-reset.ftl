<#ftl output_format="plainText">
${msg("leasecorePasswordResetTitle")}

${msg("leasecorePasswordResetIntro", realmName, user.username)}

${link}

${msg("leasecoreLinkExpires", linkExpirationFormatter(linkExpiration))}

${msg("leasecorePasswordResetIgnore")}
