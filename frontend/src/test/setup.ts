import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { afterEach, beforeEach } from 'vitest';
import { setHubTransportFactory } from '../features/workspace/market/liveMarket';
import { FakeHub } from './fakeHub';

// No test opens a real SignalR connection; tests that drive the hub install their own FakeHub.
beforeEach(() => setHubTransportFactory(() => new FakeHub()));
afterEach(() => cleanup());
