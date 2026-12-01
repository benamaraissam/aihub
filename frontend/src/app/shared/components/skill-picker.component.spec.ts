import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AppConfigService } from '../../core/config/app-config.service';
import { SkillPickerComponent } from './skill-picker.component';

const API = 'http://127.0.0.1:5080';
const skill = (name: string, description = `${name} skill`) => ({ id: name, name, description, icon_url: null });

@Component({
  imports: [SkillPickerComponent],
  template: `<app-skill-picker [(names)]="names" />`,
})
class HostComponent {
  readonly names = signal<string[]>(['pdf-processing']);
}

describe('SkillPickerComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  let http: HttpTestingController;
  let el: HTMLElement;
  let box: HTMLInputElement;

  const settle = async (ms = 0) => {
    TestBed.tick();
    await new Promise((r) => setTimeout(r, ms));
    TestBed.tick();
  };
  const typeText = async (text: string) => {
    box.value = text;
    box.dispatchEvent(new Event('input'));
    await settle(250);
  };
  const press = async (key: string) => {
    box.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
    await settle();
  };
  const chips = () => [...el.querySelectorAll('[data-testid="skill-chip"]')].map((c) => c.textContent?.trim());
  const suggestions = () => [...el.querySelectorAll('[data-testid="skill-suggestion"]')].map((s) => s.querySelector('.font-mono')?.textContent?.trim());

  beforeEach(async () => {
    TestBed.configureTestingModule({ imports: [HostComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(HostComponent);
    el = fixture.nativeElement as HTMLElement;
    await settle();
    box = el.querySelector<HTMLInputElement>('[data-testid="skill-picker-input"]')!;
  });

  afterEach(() => http.verify());

  it('suggests published skills as you type and adds the picked one as a chip', async () => {
    expect(chips()).toEqual(['pdf-processing']);
    box.dispatchEvent(new Event('focus'));
    await settle(250);
    http.expectOne((r) => r.url === `${API}/api/skills` && r.params.get('sort') === 'popular').flush({ items: [skill('pdf-processing'), skill('code-review')], total: 2 });
    await settle();
    expect(suggestions()).toEqual(['code-review']); // already chosen ones are not suggested

    await typeText('sql');
    http.expectOne((r) => r.url === `${API}/api/skills` && r.params.get('q') === 'sql').flush({ items: [skill('sql-query-review'), skill('sql-lint')], total: 2 });
    await settle();
    expect(suggestions()).toEqual(['sql-query-review', 'sql-lint']);

    await press('ArrowDown');
    await press('Enter');
    expect(fixture.componentInstance.names()).toEqual(['pdf-processing', 'sql-lint']);
    expect(box.value).toBe('');
    http.match(() => true).filter((r) => !r.cancelled).forEach((r) => r.flush({ items: [], total: 0 }));
  });

  it('keeps typed names, and Backspace on an empty box removes the last chip', async () => {
    box.dispatchEvent(new Event('focus'));
    await typeText('My-Skill, other ');
    expect(fixture.componentInstance.names()).toEqual(['pdf-processing', 'my-skill', 'other']);

    await press('Backspace');
    expect(fixture.componentInstance.names()).toEqual(['pdf-processing', 'my-skill']);

    await typeText('draft');
    box.dispatchEvent(new Event('blur'));
    await settle();
    expect(fixture.componentInstance.names()).toEqual(['pdf-processing', 'my-skill', 'draft']);
    http.match(() => true).filter((r) => !r.cancelled).forEach((r) => r.flush({ items: [], total: 0 }));
  });
});
