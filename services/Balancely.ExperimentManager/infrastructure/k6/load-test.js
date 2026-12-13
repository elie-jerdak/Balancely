
import http from 'k6/http';
import { check, sleep } from 'k6';

const BASE_URL = __ENV.BASE_URL || 'http://nginx';

export const options = {
    scenarios: {
        load_test: {
            executor: 'constant-vus',
            vus: 5,
            duration: '30s',
        },
    },
    thresholds: {
        http_req_failed: ['rate<0.05'],
        http_req_duration: ['p(95)<1000'],
    },
};

export default function () {
    const response = http.get(`${BASE_URL}/api/test`);

    check(response, {
        'status is 200': (r) => r.status === 200,
    });

    sleep(1);
}
