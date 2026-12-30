import { TestBed } from '@angular/core/testing';
import { LoginPlaceholder } from './login-placeholder';

describe('LoginPlaceholder', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [LoginPlaceholder],
    }).compileComponents();
  });

  it('clearly states that sign-in is not implemented yet', () => {
    const fixture = TestBed.createComponent(LoginPlaceholder);
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('ServiceDesk');
    expect(text).toContain('Sign-in is not available yet');
  });

  it('does not render fake login controls or inert buttons', () => {
    const fixture = TestBed.createComponent(LoginPlaceholder);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('form, input, button, a, [role="button"]')).toBeNull();
  });
});
