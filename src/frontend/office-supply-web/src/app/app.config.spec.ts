import { HttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { appConfig } from './app.config';

describe('Application antiforgery configuration', () => {
  let client: HttpClient;
  let requests: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [...appConfig.providers, provideHttpClientTesting()],
    });
    client = TestBed.inject(HttpClient);
    requests = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    document.cookie = 'XSRF-TOKEN=; Max-Age=0; Path=/';
    requests.verify();
  });

  it('uses the current antiforgery token for each relative API mutation', () => {
    document.cookie = 'XSRF-TOKEN=initial-token; Path=/';
    client.post('/api/v1/auth/login', {}).subscribe();
    const login = requests.expectOne({ method: 'POST', url: '/api/v1/auth/login' });
    expect(login.request.headers.get('X-XSRF-TOKEN')).toBe('initial-token');
    login.flush(null);

    document.cookie = 'XSRF-TOKEN=replacement-token; Path=/';
    client.post('/api/v1/auth/logout', {}).subscribe();
    const logout = requests.expectOne({ method: 'POST', url: '/api/v1/auth/logout' });
    expect(logout.request.headers.get('X-XSRF-TOKEN')).toBe('replacement-token');
    logout.flush(null);
  });

  it('omits the antiforgery token for safe methods and cross-origin mutations', () => {
    document.cookie = 'XSRF-TOKEN=initial-token; Path=/';
    client.get('/api/v1/auth/csrf').subscribe();
    const safeRequest = requests.expectOne({ method: 'GET', url: '/api/v1/auth/csrf' });
    expect(safeRequest.request.headers.has('X-XSRF-TOKEN')).toBe(false);
    safeRequest.flush(null);

    const crossOriginUrl = 'https://remote.example.test/api';
    client.post(crossOriginUrl, {}).subscribe();
    const externalRequest = requests.expectOne({ method: 'POST', url: crossOriginUrl });
    expect(externalRequest.request.headers.has('X-XSRF-TOKEN')).toBe(false);
    externalRequest.flush(null);
  });
});
