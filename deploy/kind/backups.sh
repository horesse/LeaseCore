#!/usr/bin/env bash
# CloudNativePG's backups and the platform's restore at a moment on a kind cluster (docs/operations.md, «Резервные копии
# и восстановление»): the operators the chart needs, the chart's PostgreSQL and RustFS, then tests/LeaseCore.Kubernetes.Tests
# with the platform's service account. CI runs it (.github/workflows/kubernetes.yml); locally it needs docker, kind,
# kubectl, helm, yq and the .NET SDK. KEEP_CLUSTER=1 leaves the cluster for a look afterwards.
set -euo pipefail

CERT_MANAGER=v1.21.2
CNPG=1.30.1
BARMAN_CLOUD=v0.15.1
NAME=${KIND_NAME:-leasecore}
NS=leasecore
ROOT=$(cd "$(dirname "$0")/../.." && pwd)
WORK=${WORK:-$ROOT/artifacts/kind}
export PGPASSWORD=${PGPASSWORD:-kind-postgres-$RANDOM$RANDOM}
S3_SECRET=kind-rustfs-$RANDOM$RANDOM
mkdir -p "$WORK"

cleanup() {
  if [ "${KEEP_CLUSTER:-}" != "1" ]; then
    kind delete cluster --name "$NAME" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

kind create cluster --name "$NAME" --wait 180s

# cert-manager: the plugin's TLS between the operator and the sidecars.
kubectl apply -f "https://github.com/cert-manager/cert-manager/releases/download/$CERT_MANAGER/cert-manager.yaml"
for d in cert-manager cert-manager-cainjector cert-manager-webhook; do
  kubectl -n cert-manager rollout status "deploy/$d" --timeout=300s
done

kubectl apply --server-side -f "https://raw.githubusercontent.com/cloudnative-pg/cloudnative-pg/release-${CNPG%.*}/releases/cnpg-$CNPG.yaml"
kubectl -n cnpg-system rollout status deploy/cnpg-controller-manager --timeout=300s

kubectl apply -f "https://github.com/cloudnative-pg/plugin-barman-cloud/releases/download/$BARMAN_CLOUD/manifest.yaml"
kubectl -n cnpg-system rollout status deploy/barman-cloud --timeout=300s

# The chart as `aspire publish` writes it, one small instance; only PostgreSQL, RustFS and the platform's access to the
# backups go on the cluster (the other images are not built here).
Deploy__Target=kubernetes Deploy__Postgres__Instances=1 Deploy__Postgres__Storage=1Gi \
  dotnet run --project "$ROOT/src/LeaseCore.AppHost" --configuration Release -- --operation publish --step publish --output-path "$WORK/helm"
helm template leasecore "$WORK/helm" --namespace "$NS" \
  --set "secrets.postgres.postgres_password=$PGPASSWORD" \
  --set "config.rustfs.rustfs_access_key=leasecore" \
  --set "secrets.rustfs.rustfs_secret_key=$S3_SECRET" > "$WORK/chart.yaml"
yq 'select(.metadata.labels."app.kubernetes.io/component" == "postgres"
        or .metadata.labels."app.kubernetes.io/component" == "rustfs"
        or (.metadata.name | test("^platform-backups")))' "$WORK/chart.yaml" > "$WORK/backups.yaml"
kubectl create namespace "$NS"
kubectl -n "$NS" apply -f "$WORK/backups.yaml"
kubectl -n "$NS" rollout status deploy/rustfs-deployment --timeout=300s
kubectl -n "$NS" wait cluster/postgres --for=condition=Ready --timeout=600s

# kubectl port-forward exits on the first broken stream (kubernetes/kubectl#1169), and a test opens and drops many
# connections: the loop brings it back. Readiness is its own "Forwarding from" line, not a probe connection, since
# a connection closed before the PostgreSQL handshake is exactly what breaks it.
(
  while true; do
    kubectl -n "$NS" port-forward svc/postgres-service 15432:5432 || true
    sleep 1
  done
) >"$WORK/port-forward.log" 2>&1 &
FORWARD=$!
trap 'kill $FORWARD 2>/dev/null || true; pkill -P $FORWARD 2>/dev/null || true; cat "$WORK/port-forward.log" || true; cleanup' EXIT
for _ in $(seq 1 30); do
  grep -q "Forwarding from" "$WORK/port-forward.log" && break
  sleep 1
done

KIND_NAMESPACE=$NS KIND_POSTGRES_PORT=15432 KIND_TOKEN=$(kubectl -n "$NS" create token platform-backups --duration=2h) \
  dotnet test --project "$ROOT/tests/LeaseCore.Kubernetes.Tests" --configuration Release
