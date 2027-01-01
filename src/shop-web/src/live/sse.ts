/**
 * Incremental parser for the data of a text/event-stream. Chunks may end anywhere, also between the
 * CR and LF of one line ending. Comments (keep-alives) and fields other than `data` are ignored.
 */
export function createSseParser(onData: (data: string) => void): (chunk: string) => void {
  let line = ''
  let data: string[] = []
  let afterCarriageReturn = false

  function endLine() {
    if (line === '') {
      if (data.length > 0) onData(data.join('\n'))
      data = []
    } else if (line === 'data' || line.startsWith('data:')) {
      data.push(line.slice(5).replace(/^ /, ''))
    }
    line = ''
  }

  return (chunk) => {
    for (const part of chunk.split(/(\r\n|\r|\n)/)) {
      if (part === '') continue
      if (part === '\n' && afterCarriageReturn) {
        // Second half of a CRLF whose first half ended the previous chunk.
        afterCarriageReturn = false
        continue
      }
      afterCarriageReturn = part === '\r'
      if (part === '\r\n' || part === '\r' || part === '\n') endLine()
      else line += part
    }
  }
}
