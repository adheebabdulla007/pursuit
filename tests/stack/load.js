// k6 load test for the public endpoints. Run by CI against the Docker Compose stack with 20,000 seeded jobs in 500 companies.
import http from 'k6/http'
import { check } from 'k6'

const API = 'http://localhost:5000'
const words = ['Engineer', 'Analyst', 'Designer', 'Manager', 'Developer', 'Nurse', 'Accountant', 'Teacher']
const locations = ['Dubai', 'Riyadh', 'Kochi', 'Remote']

export const options = {
  scenarios: {
    browse: { executor: 'constant-vus', vus: 50, duration: '30s', exec: 'browse' },
    uncached: { executor: 'constant-vus', vus: 10, duration: '30s', exec: 'uncached' },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'],
    checks: ['rate>0.99'],
    'http_req_duration{name:list}': ['p(95)<500'],
    'http_req_duration{name:detail}': ['p(95)<500'],
    'http_req_duration{name:uncached}': ['p(95)<1000'],
  },
}

const pick = (items) => items[Math.floor(Math.random() * items.length)]

export function browse() {
  const page = 1 + Math.floor(Math.random() * 5)
  const list = http.get(`${API}/api/jobs?keyword=${pick(words)}&location=${pick(locations)}&page=${page}`, { tags: { name: 'list' } })
  check(list, { 'list returns jobs': (response) => response.status === 200 && response.json('items').length > 0 })
  const id = list.json('items.0.id')
  if (id) check(http.get(`${API}/api/jobs/${id}`, { tags: { name: 'detail' } }), { 'detail is 200': (response) => response.status === 200 })
}

export function uncached() {
  // A new keyword every time, so each request reaches SQL Server.
  const response = http.get(`${API}/api/jobs?keyword=${pick(words)}%20${__VU}${__ITER}`, { tags: { name: 'uncached' } })
  check(response, { 'uncached search is 200': (result) => result.status === 200 })
}
