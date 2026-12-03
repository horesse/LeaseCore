# The Compose image includes the realm and login theme.
FROM quay.io/keycloak/keycloak:26.8.0
COPY leasecore-realm.json /opt/keycloak/data/import/leasecore-realm.json
COPY platform-realm.json /opt/keycloak/data/import/platform-realm.json
COPY providers/leasecore-keycloak-theme.jar /opt/keycloak/providers/leasecore-keycloak-theme.jar
