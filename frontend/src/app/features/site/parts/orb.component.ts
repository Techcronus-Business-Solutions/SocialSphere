import { Component, input } from '@angular/core';

/** The brand's sphere, with small posts orbiting it. Pure decoration, so it is hidden from screen readers. */
@Component({
  selector: 's-orb',
  template: `
    <div class="orb" aria-hidden="true" [style.--s]="size()">
      <i class="ring r1"><b class="moon m1"></b></i>
      <i class="ring r2"><b class="moon m2"></b></i>
      <i class="ring r3"><b class="moon m3"></b></i>
      <span class="ball"></span>
    </div>
  `,
  styles: `
    :host { display: block; }
    .orb { position: relative; width: var(--s, 18rem); aspect-ratio: 1; margin-inline: auto; perspective: 1200px; animation: bob 9s ease-in-out infinite; }
    .ball { position: absolute; inset: 14%; border-radius: 50%; background: radial-gradient(circle at 30% 26%, #fff1e2 0, #ffb36b 9%, #fd6906 24%, #ef0769 50%, #6b05e4 80%, #2a0566 100%); box-shadow: inset -1.4rem -2rem 3.4rem rgba(20, 0, 60, 0.6), inset 0.8rem 1rem 2rem rgba(255, 255, 255, 0.28), 0 0 5rem rgba(239, 7, 105, 0.55), 0 0 16rem rgba(107, 5, 228, 0.55); }
    .ball::after { content: ''; position: absolute; inset: 0; border-radius: 50%; background: conic-gradient(from 0deg, transparent, rgba(255, 255, 255, 0.18), transparent 30%); animation: spin 12s linear infinite; mix-blend-mode: soft-light; }
    .ring { position: absolute; inset: 0; border: 1px solid rgba(255, 255, 255, 0.24); border-radius: 50%; transform-style: preserve-3d; animation: spin 20s linear infinite; }
    .r1 { transform: rotateX(72deg) rotateZ(0deg); }
    .r2 { inset: -9%; transform: rotateX(64deg) rotateY(18deg); animation-duration: 28s; animation-direction: reverse; border-color: rgba(255, 255, 255, 0.14); }
    .r3 { inset: 6%; transform: rotateX(78deg) rotateY(-28deg); animation-duration: 16s; }
    .moon { position: absolute; left: 50%; top: -0.7rem; width: 1.5rem; height: 1.9rem; margin-left: -0.75rem; border-radius: 0.4rem; box-shadow: 0 0.6rem 1.6rem rgba(0, 0, 0, 0.45); }
    .m1 { background: linear-gradient(45deg, #f9ce34, #ee2a7b 55%, #6228d7); }
    .m2 { background: #1877f2; }
    .m3 { background: #fff; }
    @keyframes spin { to { transform: var(--end, rotateX(72deg)) rotateZ(360deg); } }
    @keyframes bob { 50% { transform: translateY(-1rem); } }
    .r1 { --end: rotateX(72deg); }
    .r2 { --end: rotateX(64deg) rotateY(18deg); }
    .r3 { --end: rotateX(78deg) rotateY(-28deg); }
  `,
})
export class OrbComponent {
  readonly size = input('18rem');
}
