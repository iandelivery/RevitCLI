package client

// JSONContentType is the Content-Type of every JSON body the client
// posts. The charset is named because a bridge that reads a body without
// one falls back to the ANSI codepage of its machine.
const JSONContentType = "application/json; charset=utf-8"
