using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VirtualMemorySimulator
{
    public class VirtualMemoryArrayChar : IVirtualMemoryArray<string>
    {
        private const int PAGE_SIZE_BYTES = 512;
        private const int PAGE_HEADER_SIZE = 512;
        private const int TOTAL_PAGE_SIZE = PAGE_HEADER_SIZE + PAGE_SIZE_BYTES;
        private const int BUFFER_SIZE_PAGES = 3;
        private const string SIGNATURE = "VM";
        private const char TYPE_CHAR = 'C';

        private int _stringLength;
        private int _elementSize;
        private int _elementsPerPage;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FileHeader
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)]
            public byte[] Signature;
            public long ArraySize;
            public char ElementType;
            public int StringLength;
        }

        private struct PageInMemory
        {
            public long AbsolutePageNumber;
            public bool IsDirty;
            public DateTime LastAccessTime;
            public byte[] Bitmap;
            public byte[] Data;
        }

        private FileStream _fileStream;
        private readonly string _filePath;
        private long _arraySize;
        private int _totalPagesInFile;
        private PageInMemory[] _pageBuffer;
        private readonly object _lockObject = new object();
        private bool _isOpen = false;

        public bool IsOpen { get { return _isOpen; } }
        public long ArraySize { get { return _arraySize; } }

        public VirtualMemoryArrayChar(string filePath, long arraySize, int stringLength)
        {
            _filePath = filePath;
            _arraySize = arraySize;
            _stringLength = stringLength;

            _elementSize = _stringLength * sizeof(char);
            _elementsPerPage = PAGE_SIZE_BYTES / _elementSize;
            if (_elementsPerPage == 0) _elementsPerPage = 1;

            _totalPagesInFile = (int)Math.Ceiling((double)arraySize / _elementsPerPage);

            try
            {
                bool fileExists = File.Exists(filePath);
                _fileStream = new FileStream(filePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

                if (!fileExists || _fileStream.Length == 0)
                {
                    InitializeNewFile();
                }
                else
                {
                    LoadHeaderAndValidate();
                }

                _pageBuffer = new PageInMemory[BUFFER_SIZE_PAGES];
                for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
                {
                    _pageBuffer[i].Bitmap = new byte[PAGE_HEADER_SIZE];
                    _pageBuffer[i].Data = new byte[PAGE_SIZE_BYTES];
                    _pageBuffer[i].AbsolutePageNumber = -1;
                    _pageBuffer[i].IsDirty = false;
                    _pageBuffer[i].LastAccessTime = DateTime.MinValue;
                }

                for (int i = 0; i < Math.Min(BUFFER_SIZE_PAGES, _totalPagesInFile); i++)
                {
                    LoadPageIntoBuffer(i, i);
                }

                _isOpen = true;
            }
            catch (Exception ex)
            {
                throw new IOException($"Ошибка при инициализации виртуальной памяти: {ex.Message}", ex);
            }
        }

        private void InitializeNewFile()
        {
            byte[] signatureBytes = Encoding.ASCII.GetBytes(SIGNATURE);
            BinaryWriter writer = new BinaryWriter(_fileStream);

            writer.Write(signatureBytes);
            writer.Write(_arraySize);
            writer.Write(TYPE_CHAR);
            writer.Write(_stringLength);

            long totalFileSize = 2 + 8 + 2 + 4 + (long)_totalPagesInFile * TOTAL_PAGE_SIZE;

            try
            {
                _fileStream.SetLength(totalFileSize);
            }
            catch (IOException ex)
            {
                throw new IOException($"Недостаточно места на диске для создания файла размером {totalFileSize} байт.", ex);
            }

            writer.Flush();
        }

        private void LoadHeaderAndValidate()
        {
            _fileStream.Seek(0, SeekOrigin.Begin);
            byte[] signatureBuffer = new byte[2];
            _fileStream.Read(signatureBuffer, 0, 2);
            string signature = Encoding.ASCII.GetString(signatureBuffer);

            if (signature != SIGNATURE)
                throw new InvalidDataException($"Сигнатура файла не соответствует ожидаемой '{SIGNATURE}'.");

            BinaryReader reader = new BinaryReader(_fileStream);
            long fileArraySize = reader.ReadInt64();
            char fileElementType = reader.ReadChar();
            int fileStringLength = reader.ReadInt32();

            if (fileArraySize != _arraySize)
                throw new InvalidDataException($"Размерность массива в файле ({fileArraySize}) не соответствует указанной ({_arraySize}).");

            if (fileElementType != TYPE_CHAR)
                throw new InvalidDataException($"Тип элементов в файле ({fileElementType}) не соответствует ожидаемому ({TYPE_CHAR}).");

            if (fileStringLength != _stringLength)
                throw new InvalidDataException($"Длина строки в файле ({fileStringLength}) не соответствует указанной ({_stringLength}).");
        }

        private long GetPageOffsetInFile(long pageNumber)
        {
            if (pageNumber < 0 || pageNumber >= _totalPagesInFile)
                throw new ArgumentOutOfRangeException(nameof(pageNumber));

            const long headerSize = 2 + 8 + 2 + 4;
            return headerSize + pageNumber * TOTAL_PAGE_SIZE;
        }

        private void LoadPageIntoBuffer(int bufferSlot, long pageNumber)
        {
            try
            {
                long offset = GetPageOffsetInFile(pageNumber);
                _fileStream.Seek(offset, SeekOrigin.Begin);

                int bytesRead = _fileStream.Read(_pageBuffer[bufferSlot].Bitmap, 0, PAGE_HEADER_SIZE);
                if (bytesRead != PAGE_HEADER_SIZE)
                    throw new IOException($"Ошибка чтения битовой карты страницы {pageNumber}.");

                bytesRead = _fileStream.Read(_pageBuffer[bufferSlot].Data, 0, PAGE_SIZE_BYTES);
                if (bytesRead != PAGE_SIZE_BYTES)
                    throw new IOException($"Ошибка чтения данных страницы {pageNumber}.");

                _pageBuffer[bufferSlot].AbsolutePageNumber = pageNumber;
                _pageBuffer[bufferSlot].IsDirty = false;
                _pageBuffer[bufferSlot].LastAccessTime = DateTime.Now;
            }
            catch (Exception ex)
            {
                throw new IOException($"Ошибка при загрузке страницы {pageNumber}: {ex.Message}", ex);
            }
        }

        private void FlushPageFromBuffer(int bufferSlot)
        {
            if (_pageBuffer[bufferSlot].AbsolutePageNumber == -1 || !_pageBuffer[bufferSlot].IsDirty)
                return;

            try
            {
                long pageNumber = _pageBuffer[bufferSlot].AbsolutePageNumber;
                long offset = GetPageOffsetInFile(pageNumber);
                _fileStream.Seek(offset, SeekOrigin.Begin);

                _fileStream.Write(_pageBuffer[bufferSlot].Bitmap, 0, PAGE_HEADER_SIZE);
                _fileStream.Write(_pageBuffer[bufferSlot].Data, 0, PAGE_SIZE_BYTES);

                _pageBuffer[bufferSlot].IsDirty = false;
                _fileStream.Flush();
            }
            catch (Exception ex)
            {
                throw new IOException($"Ошибка при выгрузке страницы {_pageBuffer[bufferSlot].AbsolutePageNumber}: {ex.Message}", ex);
            }
        }

        private int GetBufferSlotForElement(long elementIndex)
        {
            if (elementIndex < 0 || elementIndex >= _arraySize)
                throw new IndexOutOfRangeException($"Индекс {elementIndex} вне границ массива (0..{_arraySize - 1}).");

            if (!_isOpen)
                throw new InvalidOperationException("Массив не открыт.");

            long requiredPageNumber = elementIndex / _elementsPerPage;

            for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
            {
                if (_pageBuffer[i].AbsolutePageNumber == requiredPageNumber)
                {
                    _pageBuffer[i].LastAccessTime = DateTime.Now;
                    return i;
                }
            }

            int slotToReplace = FindSlotForReplacement();

            FlushPageFromBuffer(slotToReplace);
            LoadPageIntoBuffer(slotToReplace, requiredPageNumber);

            return slotToReplace;
        }

        private int FindSlotForReplacement()
        {
            int oldestSlot = 0;
            DateTime oldestTime = DateTime.MaxValue;

            for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
            {
                if (_pageBuffer[i].AbsolutePageNumber == -1)
                    return i;

                if (_pageBuffer[i].LastAccessTime < oldestTime)
                {
                    oldestTime = _pageBuffer[i].LastAccessTime;
                    oldestSlot = i;
                }
            }
            return oldestSlot;
        }

        public string this[long index]
        {
            get
            {
                lock (_lockObject)
                {
                    int bufferSlot = GetBufferSlotForElement(index);
                    int offsetInPage = (int)(index % _elementsPerPage) * _elementSize;

                    byte[] elementBytes = new byte[_elementSize];
                    Array.Copy(_pageBuffer[bufferSlot].Data, offsetInPage, elementBytes, 0, _elementSize);

                    return Encoding.Unicode.GetString(elementBytes).TrimEnd('\0');
                }
            }
            set
            {
                lock (_lockObject)
                {
                    if (value.Length > _stringLength)
                        throw new ArgumentException($"Строка слишком длинная. Максимальная длина: {_stringLength}");

                    int bufferSlot = GetBufferSlotForElement(index);
                    int offsetInPage = (int)(index % _elementsPerPage) * _elementSize;

                    byte[] newBytes = new byte[_elementSize];
                    byte[] stringBytes = Encoding.Unicode.GetBytes(value.PadRight(_stringLength, '\0'));
                    Array.Copy(stringBytes, 0, newBytes, 0, Math.Min(stringBytes.Length, _elementSize));

                    bool isChanged = false;
                    for (int i = 0; i < _elementSize; i++)
                    {
                        if (_pageBuffer[bufferSlot].Data[offsetInPage + i] != newBytes[i])
                        {
                            isChanged = true;
                            break;
                        }
                    }

                    if (isChanged)
                    {
                        Array.Copy(newBytes, 0, _pageBuffer[bufferSlot].Data, offsetInPage, _elementSize);
                        _pageBuffer[bufferSlot].IsDirty = true;

                        int byteIndex = (int)(index % _elementsPerPage) / 8;
                        int bitIndex = (int)(index % _elementsPerPage) % 8;
                        _pageBuffer[bufferSlot].Bitmap[byteIndex] |= (byte)(1 << bitIndex);

                        _pageBuffer[bufferSlot].LastAccessTime = DateTime.Now;
                    }
                }
            }
        }

        public void Flush()
        {
            if (!_isOpen) return;

            lock (_lockObject)
            {
                try
                {
                    for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
                    {
                        FlushPageFromBuffer(i);
                    }
                    _fileStream?.Flush();
                }
                catch (Exception ex)
                {
                    throw new IOException($"Ошибка при синхронизации буфера: {ex.Message}", ex);
                }
            }
        }

        public void Close()
        {
            if (_isOpen)
            {
                Flush();
                _fileStream?.Close();
                _isOpen = false;
            }
        }

        public void Dispose()
        {
            Close();
            _fileStream?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}