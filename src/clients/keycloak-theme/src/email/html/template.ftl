<#-- One layout for every letter: inline styles and tables, because mail clients drop <style> and flexbox. -->
<#macro emailLayout>
<!DOCTYPE html>
<html lang="${locale.language}" dir="${(ltr)?then('ltr','rtl')}">
<head>
    <meta charset="utf-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    <meta name="color-scheme" content="light">
    <title>${realmName}</title>
</head>
<body style="margin:0;padding:0;background:#f4f4f5;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Arial,sans-serif;font-size:14px;line-height:1.5;color:#09090b;">
<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background:#f4f4f5;">
    <tr>
        <td align="center" style="padding:40px 16px;">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="max-width:520px;">
                <tr>
                    <td style="padding:0 4px 20px;">
                        <table role="presentation" cellpadding="0" cellspacing="0" border="0">
                            <tr>
                                <td style="width:28px;height:28px;background:#18181b;border-radius:7px;color:#f97316;font-size:15px;font-weight:700;text-align:center;line-height:28px;">L</td>
                                <td style="padding-left:10px;font-size:16px;font-weight:600;color:#09090b;">${realmName}</td>
                            </tr>
                        </table>
                    </td>
                </tr>
                <tr>
                    <td style="background:#ffffff;border:1px solid #e4e4e7;border-radius:12px;padding:32px;">
                        <#nested>
                    </td>
                </tr>
                <tr>
                    <td style="padding:20px 4px 0;font-size:12px;color:#71717a;">${msg("leasecoreEmailFooter", realmName)}</td>
                </tr>
            </table>
        </td>
    </tr>
</table>
</body>
</html>
</#macro>

<#macro heading text>
<h1 style="margin:0 0 12px;font-size:20px;line-height:1.3;font-weight:600;color:#09090b;">${text}</h1>
</#macro>

<#macro paragraph muted=false>
<p style="margin:0 0 16px;color:<#if muted>#71717a<#else>#09090b</#if>;"><#nested></p>
</#macro>

<#-- A bulletproof button: a padded table cell, so Outlook keeps the shape. -->
<#macro button href label>
<table role="presentation" cellpadding="0" cellspacing="0" border="0" style="margin:8px 0 24px;">
    <tr>
        <td style="background:#18181b;border-radius:8px;">
            <a href="${href}" target="_blank" style="display:inline-block;padding:11px 20px;font-size:14px;font-weight:500;color:#fafafa;text-decoration:none;">${label}</a>
        </td>
    </tr>
</table>
</#macro>

<#macro linkFallback href>
<p style="margin:24px 0 0;padding-top:16px;border-top:1px solid #e4e4e7;font-size:12px;color:#71717a;word-break:break-all;">
    ${msg("leasecoreLinkFallback")}<br><a href="${href}" style="color:#71717a;">${href}</a>
</p>
</#macro>
