import type { MeetingLanguage } from '../../shared/meeting-prompt'

const SOFTWARE_DEV_VOCAB = [
  // Languages & runtimes
  'TypeScript', 'JavaScript', 'Python', 'Java', 'Kotlin', 'Golang', 'Rust', 'SQL',
  'Node.js', 'Deno', 'Bun', 'JVM',
  // Frontend & mobile
  'React', 'Next.js', 'Vue.js', 'Angular', 'Svelte', 'Tailwind CSS', 'Redux', 'Zustand',
  'Webpack', 'Vite', 'Electron', 'React Native', 'Flutter', 'WebSocket', 'SSR', 'CSR', 'DOM',
  // Backend & frameworks
  'Express', 'NestJS', 'Fastify', 'Spring Boot', 'Django', 'FastAPI', 'Laravel',
  'Prisma', 'TypeORM', 'Hibernate',
  // APIs & protocols
  'REST API', 'GraphQL', 'gRPC', 'Protobuf', 'JSON', 'YAML', 'OAuth', 'OIDC', 'JWT',
  'HTTPS', 'TLS', 'CORS', 'Webhook', 'OpenAPI', 'Swagger',
  // Databases & messaging
  'PostgreSQL', 'MySQL', 'MongoDB', 'Redis', 'SQLite', 'Elasticsearch', 'DynamoDB',
  'Cassandra', 'Kafka', 'RabbitMQ', 'SQS', 'Pub/Sub',
  // Cloud, infra & DevOps
  'Docker', 'Kubernetes', 'Helm', 'Terraform', 'Ansible', 'Nginx', 'AWS', 'GCP', 'Azure',
  'EC2', 'ECS', 'EKS', 'S3', 'Lambda', 'CloudFront', 'Cloudflare', 'Vercel',
  'CI/CD', 'GitHub Actions', 'GitLab', 'Jenkins', 'Linux',
  // Git & engineering workflow
  'GitHub', 'Git', 'Pull Request', 'Code Review', 'Rebase', 'Cherry-pick', 'Monorepo',
  'Agile', 'Scrum', 'Jira',
  // Architecture & system design
  'Microservices', 'Monolith', 'Event-Driven', 'CQRS', 'Saga', 'Idempotency',
  'Rate Limiting', 'Load Balancer', 'API Gateway', 'CDN', 'Sharding', 'Replication',
  'Indexing', 'ACID', 'CAP Theorem', 'Deadlock', 'Race Condition', 'Concurrency',
  'Async/Await', 'Event Loop', 'Garbage Collection',
  // Testing & observability
  'Unit Test', 'Integration Test', 'E2E', 'Jest', 'Vitest', 'Playwright', 'Cypress',
  'Prometheus', 'Grafana', 'Datadog', 'Sentry', 'OpenTelemetry',
  // AI / LLM engineering
  'LLM', 'RAG', 'Embedding', 'Vector Database', 'Fine-tuning', 'Prompt Engineering'
] as const

function buildAdditionalVocab(): { content: string }[] {
  const extra = (process.env.SPEECHMATICS_EXTRA_VOCAB ?? '')
    .split(',')
    .map(term => term.trim())
    .filter(term => term.length > 0 && term.split(/\s+/).length <= 6)
  return Array.from(new Set<string>([...SOFTWARE_DEV_VOCAB, ...extra])).map(content => ({ content }))
}

export function meetingSttBackend(): 'speechmatics' | 'muse' | 'legacy' {
  const backend = process.env.MEETING_STT_BACKEND?.trim() || 'speechmatics'
  if (backend !== 'speechmatics' && backend !== 'muse' && backend !== 'legacy') {
    throw new Error('MEETING_STT_BACKEND phải là speechmatics, muse hoặc legacy.')
  }
  return backend
}

export function speechmaticsConfig(language: MeetingLanguage) {
  const model = process.env.SPEECHMATICS_MODEL?.trim() || 'enhanced'
  if (!['melia-1', 'enhanced'].includes(model)) throw new Error('SPEECHMATICS_MODEL phải là melia-1 hoặc enhanced.')
  if (model === 'enhanced' && language === 'auto') {
    throw new Error('Speechmatics Enhanced cần chọn Tiếng Việt hoặc English. Chọn Melia 1 để nhận Việt–Anh tự động.')
  }
  return {
    message: 'StartRecognition',
    audio_format: { type: 'raw', encoding: 'pcm_s16le', sample_rate: 16000 },
    transcription_config: model === 'melia-1'
      ? { model, language: 'multi', language_hints: ['vi', 'en'], enable_partials: true }
      : { model, language, enable_partials: true, max_delay: 1.5,
          conversation_config: { end_of_utterance_silence_trigger: 1.4 },
          additional_vocab: buildAdditionalVocab() }
  }
}

export function speechmaticsCredentials() {
  const key = process.env.SPEECHMATICS_API_KEY?.trim()
  if (!key) throw new Error('Thiếu SPEECHMATICS_API_KEY. Thêm key vào .env rồi khởi động lại app. Audio sẽ được gửi tới Speechmatics.')
  const region = process.env.SPEECHMATICS_REGION?.trim() || 'global'
  if (!['global', 'eu', 'us', 'au'].includes(region)) throw new Error('SPEECHMATICS_REGION phải là global, eu, us hoặc au.')
  return { key, url: `wss://${region}.rt.speechmatics.com/v2` }
}
