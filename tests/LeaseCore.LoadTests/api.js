import http from 'k6/http';
import { check } from 'k6';

const api = __ENV.LEASECORE_API_URL;
const keycloak = __ENV.LEASECORE_KEYCLOAK_URL;
const profile = __ENV.LEASECORE_K6_PROFILE || 'load';

const endpoints = {
    current_user: 300,
    application_register: 400,
    deal_board: 400,
    contract_register: 400,
    contract_search: 400,
    contract_detail: 400,
    schedule_preview: 500,
    payment_register: 400,
    account_ledger: 500,
    fx_account_ledger: 500,
    billing_home: 500,
    portfolio: 600,
};

function scenario(exec, rate) {
    if (profile === 'smoke') {
        return { executor: 'shared-iterations', exec, vus: 1, iterations: 3, maxDuration: '30s' };
    }
    if (profile !== 'load' && profile !== 'stress') {
        throw new Error(`Unknown profile: ${profile}`);
    }
    const target = rate * (profile === 'stress' ? 3 : 1);
    return {
        executor: 'ramping-arrival-rate',
        exec,
        startRate: 1,
        timeUnit: '1s',
        preAllocatedVUs: profile === 'stress' ? 30 : 10,
        maxVUs: profile === 'stress' ? 60 : 20,
        stages: [
            { target, duration: '20s' },
            { target, duration: '60s' },
            { target: 1, duration: '10s' },
        ],
        gracefulStop: '10s',
    };
}

export const options = {
    scenarios: { workspace: scenario('workspace', 6), finance: scenario('finance', 6) },
    thresholds: {
        checks: ['rate==1'],
        dropped_iterations: ['count==0'],
        ...Object.fromEntries(Object.entries(endpoints).flatMap(([name, p95]) => [
            [`http_req_duration{endpoint:${name}}`, [`p(95)<${p95}`]],
            [`http_req_failed{endpoint:${name}}`, ['rate<0.01']],
        ])),
    },
    summaryTrendStats: ['avg', 'med', 'p(95)', 'p(99)', 'max', 'count'],
    systemTags: ['status', 'method', 'name', 'scenario', 'expected_response', 'error_code'],
};

function params(token, name) {
    return {
        headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
        tags: name ? { name, endpoint: name } : { name: 'setup' },
        timeout: '10s',
        redirects: 0,
    };
}

function request(token, method, path, body, name) {
    return http.request(method, `${api}${path}`, body == null ? null : JSON.stringify(body), params(token, name));
}

function required(response, description) {
    if (response.status !== 200) {
        throw new Error(`${description}: HTTP ${response.status}${response.error_code ? ` (k6 ${response.error_code})` : ''}`);
    }
    return response.json();
}

export function setup() {
    const auth = http.post(`${keycloak}/protocol/openid-connect/token`, {
        grant_type: 'password',
        client_id: 'leasecore-demo',
        client_secret: __ENV.DEMO_CLIENT_SECRET,
        username: 'hq.admin',
        password: __ENV.DEMO_PASSWORD,
        scope: 'openid',
    }, { headers: { Host: __ENV.LEASECORE_KEYCLOAK_HOST }, tags: { name: 'setup' }, redirects: 0 });
    const { access_token: token } = required(auth, 'Keycloak demo login');
    required(request(token, 'GET', '/api/me'), 'API authentication');

    const { items } = required(request(token, 'POST', '/api/search/contracts', { pageSize: 50 }), 'Contract register');
    const contracts = items.filter(c => c.applicationId && c.number).slice(0, 5);
    if (contracts.length === 0) {
        throw new Error('Empty contract index. Run demo-seed in Aspire and wait for the contracts to be indexed.');
    }

    const fixtures = contracts.map(contract => {
        required(request(token, 'GET', `/api/contracts/${contract.id}`), 'Contract detail');
        required(request(token, 'GET', `/api/billing/contracts/${contract.id}`), 'Contract ledger');
        required(request(token, 'POST', `/api/applications/${contract.applicationId}/schedule`, {}), 'Schedule preview');
        return { id: contract.id, applicationId: contract.applicationId, number: contract.number };
    });
    const operations = required(request(token, 'POST', '/api/search/contracts', { q: 'OPS-', pageSize: 50 }), 'Operations demo');
    let fxLedger;
    for (const contract of operations.items.filter(c => c.currency === 'EUR')) {
        const path = `/api/billing/contracts/${contract.id}`;
        const account = required(request(token, 'GET', path), 'Currency clause ledger');
        if (account.currencyClause?.length > 0) {
            // Exercise a date deep into the schedule even on a freshly seeded stand.
            const lastDue = account.charges[account.charges.length - 1].dueDate;
            fxLedger = `${path}?on=${lastDue}`;
            required(request(token, 'GET', fxLedger), 'Currency clause ledger on date');
            break;
        }
    }
    if (!fxLedger) throw new Error('Currency clause fixture is missing. Run demo-seed in Aspire.');
    console.log(`LeaseCore ${profile} profile, ${fixtures.length} demo contracts`);
    return { token, fixtures, fxLedger };
}

function verify(response, name, valid) {
    const ok = check(response, {
        [`${name}: HTTP and payload`]: res => {
            if (res.status !== 200) return false;
            try {
                return valid(res.json());
            } catch {
                return false;
            }
        },
    });
    if (!ok) console.error(`${name}: unexpected response (HTTP ${response.status}, k6 ${response.error_code || 0})`);
}

function measure(token, name, method, path, valid, body) {
    verify(request(token, method, path, body, name), name, valid);
}

export function workspace({ token, fixtures }) {
    const contract = fixtures[(__VU + __ITER) % fixtures.length];
    measure(token, 'current_user', 'GET', '/api/me', value => !!value);
    measure(token, 'application_register', 'GET', '/api/applications?pageSize=25', value => value.items?.length > 0);
    measure(token, 'deal_board', 'GET', '/api/deals', value => !!value);
    measure(token, 'contract_register', 'POST', '/api/search/contracts', value => value.items?.length > 0, { pageSize: 25 });
    measure(token, 'contract_search', 'POST', '/api/search/contracts',
        value => value.items?.some(row => row.id === contract.id), { q: contract.number });
    measure(token, 'contract_detail', 'GET', `/api/contracts/${contract.id}`, value => value.id === contract.id);
    measure(token, 'schedule_preview', 'POST', `/api/applications/${contract.applicationId}/schedule`,
        value => value.schedule?.lines?.length > 0, {});
}

export function finance({ token, fixtures, fxLedger }) {
    const contract = fixtures[(__VU + __ITER) % fixtures.length];
    measure(token, 'payment_register', 'GET', '/api/payments?pageSize=25', value => Array.isArray(value.items));
    measure(token, 'account_ledger', 'GET', `/api/billing/contracts/${contract.id}`, value => Array.isArray(value.charges));
    measure(token, 'fx_account_ledger', 'GET', fxLedger, value => value.currencyClause?.length > 0);
    measure(token, 'billing_home', 'GET', '/api/billing/home', value => !!value);
    measure(token, 'portfolio', 'GET', '/api/billing/portfolio', value => value.balances?.length > 0);
}

export function handleSummary(data) {
    const lines = ['LeaseCore k6', 'Endpoint                  Requests    p50 ms    p95 ms    p99 ms    HTTP errors'];
    for (const name of Object.keys(endpoints)) {
        const time = data.metrics[`http_req_duration{endpoint:${name}}`]?.values;
        const failures = data.metrics[`http_req_failed{endpoint:${name}}`]?.values;
        if (time?.count > 0) {
            const columns = [time.count, time.med.toFixed(1), time['p(95)'].toFixed(1), time['p(99)'].toFixed(1),
                `${((failures?.rate || 0) * 100).toFixed(2)}%`];
            lines.push(`${name.padEnd(24)}${columns.map(value => String(value).padStart(10)).join('')}`);
        }
    }
    if (lines.length === 2) lines.push('No measured requests. Check the setup error above.');
    lines.push(`Checks passed: ${data.metrics.checks?.values.passes ?? 0}; failed: ${data.metrics.checks?.values.fails ?? 0}`);
    lines.push(`Dropped iterations: ${data.metrics.dropped_iterations?.values.count ?? 0}`);
    return { stdout: `${lines.join('\n')}\n`, [`/results/${profile}.json`]: JSON.stringify(data, null, 2) };
}
