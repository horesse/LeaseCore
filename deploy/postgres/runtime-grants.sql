-- Run in the dedicated LeaseCore application database after the first migration.
-- Required psql variables: leasecore_owner and leasecore_runtime. Create both logins outside this script.
\set ON_ERROR_STOP on

grant connect on database :"DBNAME" to :"leasecore_runtime";
set role :"leasecore_owner";

select format('grant usage on schema %I to %I;', nspname, :'leasecore_runtime')
from pg_namespace
where nspowner = current_user::regrole
  and nspname not in ('public', 'information_schema')
  and nspname not like 'pg\_%'
\gexec

select format(
    'grant select, insert, update, delete on all tables in schema %1$I to %2$I; grant usage, select on all sequences in schema %1$I to %2$I;',
    nspname, :'leasecore_runtime')
from pg_namespace
where nspowner = current_user::regrole
  and nspname not in ('public', 'information_schema')
  and nspname not like 'pg\_%'
\gexec

alter default privileges grant select, insert, update, delete on tables to :"leasecore_runtime";
alter default privileges grant usage, select on sequences to :"leasecore_runtime";
grant execute on function audit.delete_expired_entries(timestamptz, integer) to :"leasecore_runtime";
grant execute on function audit.delete_party_entries(bigint, bigint) to :"leasecore_runtime";
reset role;
