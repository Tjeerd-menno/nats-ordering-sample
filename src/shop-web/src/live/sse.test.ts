import { createSseParser } from './sse'

function parse(chunks: string[]) {
  const events: string[] = []
  const push = createSseParser((data) => events.push(data))
  chunks.forEach(push)
  return events
}

describe('createSseParser', () => {
  const stream = ': keep-alive\r\n\r\ndata: {"id":"1"}\r\n\r\n: keep-alive\r\n\r\ndata: {"id":"2"}\r\n\r\n'

  it('reads events and skips keep-alives', () => {
    expect(parse([stream])).toEqual(['{"id":"1"}', '{"id":"2"}'])
  })

  it.each([stream, stream.replaceAll('\r\n', '\n'), stream.replaceAll('\r\n', '\r')])(
    'gives the same events wherever the stream is cut',
    (text) => {
      for (let cut = 0; cut <= text.length; cut++) {
        expect(parse([text.slice(0, cut), text.slice(cut)])).toEqual(['{"id":"1"}', '{"id":"2"}'])
      }
      expect(parse([...text])).toEqual(['{"id":"1"}', '{"id":"2"}'])
    },
  )

  it('joins data lines and ignores other fields', () => {
    expect(parse(['event: order\nid: 7\ndata: a\ndata:b\n\n'])).toEqual(['a\nb'])
  })

  it('holds back an event that is not finished', () => {
    expect(parse(['data: {"id":"1"}\n'])).toEqual([])
  })
})
