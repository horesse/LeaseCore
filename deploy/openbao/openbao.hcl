# OpenBao of LeaseCore (docs/operations.md, «Секреты»): the passwords of the companies' database roles.
# Unsealed by the static key from BAO_UNSEAL_KEY and initialised by itself on the first start: the KV store `leasecore`,
# the platform's role that writes the companies' secrets and LeaseCore's that reads them (AppRole, ids from the env).
ui = false
disable_mlock = true

listener "tcp" {
  address     = "0.0.0.0:8200"
  tls_disable = true
}

storage "file" {
  path = "/openbao/file"
}

seal "static" {
  current_key_id = "leasecore-1"
  current_key    = "env://BAO_UNSEAL_KEY"
}

initialize "secrets" {
  request "mount-kv" {
    operation = "update"
    path      = "sys/mounts/leasecore"
    data      = { type = "kv", options = { version = "2" } }
  }
}

initialize "policies" {
  request "platform" {
    operation = "update"
    path      = "sys/policies/acl/leasecore-platform"
    data = {
      policy = "path \"leasecore/data/tenants/*\" { capabilities = [\"create\", \"read\", \"update\", \"delete\"] }\npath \"leasecore/metadata/tenants/*\" { capabilities = [\"read\", \"delete\", \"list\"] }"
    }
  }
  request "leasecore" {
    operation = "update"
    path      = "sys/policies/acl/leasecore-api"
    data      = { policy = "path \"leasecore/data/tenants/*\" { capabilities = [\"read\"] }" }
  }
}

initialize "approle" {
  request "enable" {
    operation = "update"
    path      = "sys/auth/approle"
    data      = { type = "approle" }
  }
  request "platform-role" {
    operation = "update"
    path      = "auth/approle/role/platform"
    data      = { token_policies = ["leasecore-platform"], token_ttl = "1h", token_max_ttl = "4h" }
  }
  request "platform-role-id" {
    operation = "update"
    path      = "auth/approle/role/platform/role-id"
    data      = { role_id = "platform" }
  }
  request "platform-secret-id" {
    operation = "update"
    path      = "auth/approle/role/platform/custom-secret-id"
    data      = { secret_id = { eval_type = "string", eval_source = "env", env_var = "BAO_PLATFORM_SECRET" } }
  }
  request "leasecore-role" {
    operation = "update"
    path      = "auth/approle/role/leasecore"
    data      = { token_policies = ["leasecore-api"], token_ttl = "1h", token_max_ttl = "4h" }
  }
  request "leasecore-role-id" {
    operation = "update"
    path      = "auth/approle/role/leasecore/role-id"
    data      = { role_id = "leasecore" }
  }
  request "leasecore-secret-id" {
    operation = "update"
    path      = "auth/approle/role/leasecore/custom-secret-id"
    data      = { secret_id = { eval_type = "string", eval_source = "env", env_var = "BAO_LEASECORE_SECRET" } }
  }
}
