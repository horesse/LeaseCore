# Keycloak of a published stand (docs/compose.md, docs/kubernetes.md): the realm and the login theme are in the image,
# so neither Docker Compose nor Kubernetes needs a file from the repository at run time. `dotnet run` mounts the same
# files instead (AppHost.cs). The tag follows WithImageTag of the keycloak resource.
FROM quay.io/keycloak/keycloak:26.8.0
COPY leasecore-realm.json /opt/keycloak/data/import/leasecore-realm.json
COPY platform-realm.json /opt/keycloak/data/import/platform-realm.json
COPY providers/leasecore-keycloak-theme.jar /opt/keycloak/providers/leasecore-keycloak-theme.jar
