import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';

export type StatTone = 'entry' | 'exit' | 'warning' | 'neutral';

@Component({
  selector: 'app-stat-card',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './stat-card.component.html',
  styleUrl: './stat-card.component.scss',
})
export class StatCardComponent {
  @Input({ required: true }) label!: string;
  @Input({ required: true }) value!: string | number;
  @Input() subtitle = '';
  @Input() badgeText = '';
  @Input() tone: StatTone = 'neutral';
  @Input() subtitleHighlight: 'default' | 'warning' | 'success' = 'default';
  @Input() valueHighlight: 'default' | 'warning' | 'success' | 'danger' | 'brand' = 'default';
}
