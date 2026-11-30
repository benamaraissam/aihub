import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { ApiError, toApiError } from './api-error';

const problem = (status: number, body: unknown) =>
  new HttpErrorResponse({ status, statusText: 'Error', error: body, headers: new HttpHeaders({ 'content-type': 'application/problem+json' }) });

describe('toApiError', () => {
  it('uses the problem detail as the message and keeps field errors', () => {
    const e = toApiError(problem(422, { title: 'One or more validation errors occurred.', status: 422, detail: 'Unknown frontmatter keys: foo', errors: { files: ['Unknown frontmatter keys: foo'] } }));
    expect(e).toBeInstanceOf(ApiError);
    expect(e.status).toBe(422);
    expect(e.message).toBe('Unknown frontmatter keys: foo');
    expect(e.title).toBe('One or more validation errors occurred.');
    expect(e.fieldMessages).toEqual(['files: Unknown frontmatter keys: foo']);
  });

  it('joins field errors when there is no detail', () => {
    const e = toApiError(problem(400, { title: 'Bad request', errors: { version: ['must be semver'], name: ['name is required'] } }));
    expect(e.message).toBe('must be semver; name is required');
    expect(e.fieldMessages).toEqual(['version: must be semver', 'name is required']);
  });

  it('falls back to the title, then to the status', () => {
    expect(toApiError(problem(403, { title: 'Forbidden' })).message).toBe('Forbidden');
    expect(toApiError(new HttpErrorResponse({ status: 500, statusText: 'Internal Server Error' })).message).toBe('500 Internal Server Error');
  });

  it('parses problem JSON delivered as a string and plain-text bodies', () => {
    expect(toApiError(problem(409, JSON.stringify({ detail: 'Version 1.0.0 already exists' }))).message).toBe('Version 1.0.0 already exists');
    expect(toApiError(new HttpErrorResponse({ status: 502, error: 'upstream timed out' })).message).toBe('upstream timed out');
  });

  it('reports network failures (status 0) clearly', () => {
    const e = toApiError(new HttpErrorResponse({ status: 0, error: new ProgressEvent('error') }));
    expect(e.status).toBe(0);
    expect(e.message).toMatch(/Cannot reach the MCP Store API/);
  });

  it('flags 404s and passes ApiError through unchanged', () => {
    const e = new ApiError(404, 'Not found');
    expect(toApiError(e)).toBe(e);
    expect(e.isNotFound).toBe(true);
    expect(toApiError(new Error('boom')).message).toBe('boom');
  });
});
